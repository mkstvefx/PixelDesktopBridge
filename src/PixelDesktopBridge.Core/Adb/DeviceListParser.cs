using System.Globalization;
using System.Text;

namespace PixelDesktopBridge.Core.Adb;

/// <summary>
/// Parses the two device list formats of the ADB server: the text form of the <c>Devices</c> protocol buffer (platform-tools 35
/// and newer, which also reports USB speeds) and the classic <c>adb devices -l</c> lines.
/// </summary>
internal static class DeviceListParser
{
    public static IReadOnlyList<AdbDevice> ParseLines(string text)
    {
        var devices = new List<AdbDevice>();
        foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] fields = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length < 2)
            {
                continue;
            }

            string model = "";
            string code = "";
            foreach (string field in fields.AsSpan(2))
            {
                int colon = field.IndexOf(':', StringComparison.Ordinal);
                if (colon <= 0)
                {
                    continue;
                }

                string value = field[(colon + 1)..];
                switch (field[..colon])
                {
                    case "model":
                        model = value;
                        break;
                    case "device":
                        code = value;
                        break;
                    default:
                        break;
                }
            }

            devices.Add(new AdbDevice
            {
                Serial = fields[0],
                State = ParseLineState(fields[1]),
                Connection = AdbDevice.ClassifySerial(fields[0]),
                Model = RestoreModelName(model),
                DeviceCode = code,
            });
        }

        return devices;
    }

    public static IReadOnlyList<AdbDevice> ParseProtoText(string text)
    {
        var devices = new List<AdbDevice>();
        var reader = new ProtoTextReader(text);
        while (reader.TryReadName(out string name))
        {
            if (name == "device" && reader.TryOpenMessage())
            {
                devices.Add(ReadDevice(ref reader));
            }
            else
            {
                reader.SkipValue();
            }
        }

        return devices;
    }

    private static AdbDevice ReadDevice(ref ProtoTextReader reader)
    {
        string serial = "";
        string model = "";
        string code = "";
        string connection = "";
        var state = AdbDeviceState.Unknown;
        int? negotiated = null;
        int? max = null;

        while (reader.TryReadName(out string name))
        {
            switch (name)
            {
                case "serial":
                    serial = reader.ReadScalar();
                    break;
                case "state":
                    state = ParseProtoState(reader.ReadScalar());
                    break;
                case "model":
                    model = reader.ReadScalar();
                    break;
                case "device":
                    code = reader.ReadScalar();
                    break;
                case "connection_type":
                    connection = reader.ReadScalar();
                    break;
                case "negotiated_speed":
                    negotiated = ParseSpeed(reader.ReadScalar());
                    break;
                case "max_speed":
                    max = ParseSpeed(reader.ReadScalar());
                    break;
                default:
                    reader.SkipValue();
                    break;
            }
        }

        reader.CloseMessage();

        AdbConnectionType type = AdbDevice.ClassifySerial(serial);
        if (type == AdbConnectionType.Usb && connection == "SOCKET")
        {
            type = AdbConnectionType.Network;
        }

        return new AdbDevice
        {
            Serial = serial,
            State = state,
            Connection = type,
            Model = RestoreModelName(model),
            DeviceCode = code,
            NegotiatedSpeedMbps = negotiated,
            MaxSpeedMbps = max,
        };
    }

    private static string RestoreModelName(string model) => model.Replace('_', ' ').Trim();

    private static int? ParseSpeed(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int speed) && speed > 0 ? speed : null;

    private static AdbDeviceState ParseLineState(string state) => state switch
    {
        "device" => AdbDeviceState.Online,
        "unauthorized" => AdbDeviceState.Unauthorized,
        "authorizing" => AdbDeviceState.Authorizing,
        "connecting" => AdbDeviceState.Connecting,
        "offline" => AdbDeviceState.Offline,
        "bootloader" => AdbDeviceState.Bootloader,
        "recovery" or "sideload" or "rescue" => AdbDeviceState.Recovery,
        "no" => AdbDeviceState.NoPermission, // "no permissions (reason); see [link]"
        _ => AdbDeviceState.Unknown,
    };

    private static AdbDeviceState ParseProtoState(string state) => state switch
    {
        "DEVICE" => AdbDeviceState.Online,
        "UNAUTHORIZED" => AdbDeviceState.Unauthorized,
        "AUTHORIZING" => AdbDeviceState.Authorizing,
        "CONNECTING" => AdbDeviceState.Connecting,
        "OFFLINE" or "DETACHED" => AdbDeviceState.Offline,
        "NOPERMISSION" => AdbDeviceState.NoPermission,
        "BOOTLOADER" => AdbDeviceState.Bootloader,
        "RECOVERY" or "SIDELOAD" or "RESCUE" => AdbDeviceState.Recovery,
        _ => AdbDeviceState.Unknown,
    };

    /// <summary>Minimal reader for the protocol buffer text format. It tolerates unknown fields and never throws on malformed input.</summary>
    private ref struct ProtoTextReader(string text)
    {
        private readonly ReadOnlySpan<char> _text = text;
        private int _position;

        public bool TryReadName(out string name)
        {
            SkipWhitespace();
            int start = _position;
            while (_position < _text.Length && (char.IsAsciiLetterOrDigit(_text[_position]) || _text[_position] == '_'))
            {
                _position++;
            }

            name = _text[start.._position].ToString();
            return name.Length > 0;
        }

        public bool TryOpenMessage()
        {
            SkipWhitespace();
            if (_position < _text.Length && _text[_position] == ':')
            {
                _position++;
                SkipWhitespace();
            }

            if (_position < _text.Length && _text[_position] == '{')
            {
                _position++;
                return true;
            }

            return false;
        }

        public void CloseMessage()
        {
            SkipWhitespace();
            if (_position < _text.Length && _text[_position] == '}')
            {
                _position++;
            }
            else
            {
                _position = _text.Length;
            }
        }

        public string ReadScalar()
        {
            SkipWhitespace();
            if (_position < _text.Length && _text[_position] == ':')
            {
                _position++;
            }

            SkipWhitespace();
            if (_position < _text.Length && _text[_position] == '"')
            {
                return ReadQuoted();
            }

            int start = _position;
            while (_position < _text.Length && !char.IsWhiteSpace(_text[_position]) && _text[_position] is not ('}' or ';' or ','))
            {
                _position++;
            }

            return _text[start.._position].ToString();
        }

        public void SkipValue()
        {
            if (!TryOpenMessage())
            {
                string value = ReadScalar();
                if (value.Length == 0 && _position < _text.Length && _text[_position] is not '}')
                {
                    _position++; // unknown punctuation: make progress
                }

                return;
            }

            // Not recursive, because how deep the messages are nested is up to the sender.
            for (int depth = 1; depth > 0 && _position < _text.Length;)
            {
                switch (_text[_position])
                {
                    case '"':
                        ReadQuoted();
                        break;
                    case '{':
                        depth++;
                        _position++;
                        break;
                    case '}':
                        depth--;
                        _position++;
                        break;
                    default:
                        _position++;
                        break;
                }
            }
        }

        private string ReadQuoted()
        {
            var value = new StringBuilder();
            _position++;
            while (_position < _text.Length && _text[_position] != '"')
            {
                char c = _text[_position++];
                if (c == '\\' && _position < _text.Length)
                {
                    c = _text[_position++];
                    c = c switch { 'n' => '\n', 't' => '\t', 'r' => '\r', _ => c };
                }

                value.Append(c);
            }

            _position = Math.Min(_position + 1, _text.Length);
            return value.ToString();
        }

        private void SkipWhitespace()
        {
            while (_position < _text.Length && char.IsWhiteSpace(_text[_position]))
            {
                _position++;
            }
        }
    }
}
