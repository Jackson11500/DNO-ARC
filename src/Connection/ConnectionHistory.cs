using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DnoCoop.Runtime
{
    public static class ConnectionHistory
    {
        public static int LoadCapacity(string directory)
        {
            string path = Path.Combine(directory, "DnoCoop.Room.cfg");
            if (!File.Exists(path)) return 6;
            if (new FileInfo(path).Length > 16384) throw new InvalidDataException("DnoCoop.Room.cfg is too large");
            bool room = false, found = false; int capacity = 6;
            foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                if (line.StartsWith("[")) { room = line.Equals("[Room]", StringComparison.OrdinalIgnoreCase); continue; }
                int equals = line.IndexOf('=');
                if (!room || equals < 0 || !line.Substring(0, equals).Trim().Equals("MaxPlayers", StringComparison.OrdinalIgnoreCase)) continue;
                if (found || !Int32.TryParse(line.Substring(equals + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out capacity) || capacity < 2 || capacity > 6)
                    throw new InvalidDataException("MaxPlayers 必须为 2 至 6（包含房主）。");
                found = true;
            }
            return capacity;
        }
        static bool Valid(ref string address, ref string port, ref string code)
        {
            address = (address ?? "").Trim(); port = (port ?? "").Trim(); code = (code ?? "").Trim();
            IPAddress parsed; int number;
            if (address.Length != 0 && (address.Split('.').Length != 4 || !IPAddress.TryParse(address, out parsed) || parsed.AddressFamily != AddressFamily.InterNetwork)) return false;
            if (!Int32.TryParse(port, NumberStyles.None, CultureInfo.InvariantCulture, out number) || number < 1 || number > 65535) return false;
            if (code.Length != 0 && code.Length != 6) return false;
            foreach (char c in code) if (c < '0' || c > '9') return false;
            port = number.ToString(CultureInfo.InvariantCulture); return true;
        }
        public static void Restore(string directory, ref string address, ref string port, ref string code)
        {
            try
            {
                string path = Path.Combine(directory, "DnoCoop.Connection.ini");
                if (!File.Exists(path) || new FileInfo(path).Length > 1024) return;
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                if (lines.Length != 4 || lines[0] != "Format=1" || !lines[1].StartsWith("Address=", StringComparison.Ordinal) || !lines[2].StartsWith("Port=", StringComparison.Ordinal) || !lines[3].StartsWith("JoinCode=", StringComparison.Ordinal)) return;
                string a = lines[1].Substring(8), p = lines[2].Substring(5), c = lines[3].Substring(9);
                if (!Valid(ref a, ref p, ref c)) return;
                address = a; port = p; code = c;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        public static void Save(string directory, string address, string port, string code)
        {
            if (!Valid(ref address, ref port, ref code)) return;
            try
            {
                string path = Path.Combine(directory, "DnoCoop.Connection.ini");
                string content = "Format=1\nAddress=" + address + "\nPort=" + port + "\nJoinCode=" + code + "\n";
                if (File.Exists(path) && new FileInfo(path).Length <= 1024 && File.ReadAllText(path, Encoding.UTF8) == content) return;
                Directory.CreateDirectory(directory);
                string pending = path + ".pending";
                File.WriteAllText(pending, content, new UTF8Encoding(false));
                File.Copy(pending, path, true); File.Delete(pending);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }
}
