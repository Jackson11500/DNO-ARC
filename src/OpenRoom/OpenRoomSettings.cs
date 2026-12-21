using System;
using System.IO;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DnoCoop.GameAdapter;
namespace DnoCoop.Runtime {
    public static class OpenRoomSettings {
        public static bool RequireJoinCode(string directory) {
            string path=Path.Combine(directory,"DnoCoop.Room.cfg");
            if(!File.Exists(path))return false;
            if(new FileInfo(path).Length>16384)throw new InvalidDataException("DnoCoop.Room.cfg is too large");
            bool room=false,found=false,value=false;
            foreach(string raw in File.ReadAllLines(path,Encoding.UTF8)) {
                string line=raw.Trim();if(line.Length==0||line.StartsWith("#")||line.StartsWith(";"))continue;
                if(line.StartsWith("[")){room=line.Equals("[Room]",StringComparison.OrdinalIgnoreCase);continue;}
                int equal=line.IndexOf('=');
                if(!room||equal<0||!line.Substring(0,equal).Trim().Equals("RequireJoinCode",StringComparison.OrdinalIgnoreCase))continue;
                if(found||!Boolean.TryParse(line.Substring(equal+1).Trim(),out value))throw new InvalidDataException("RequireJoinCode 必须为 true 或 false，且不能重复。");
                found=true;
            }
            return value;
        }
        public static string Port(string text) {
            int value;if(!Int32.TryParse((text??"").Trim(),NumberStyles.None,CultureInfo.InvariantCulture,out value)||value<1||value>65535)throw new InvalidDataException("监听 UDP 端口必须为 1 至 65535。");
            return value.ToString(CultureInfo.InvariantCulture);
        }
        public static string LoadHostPort(string directory) {
            try {string path=Path.Combine(directory,"DnoCoop.Host.ini");if(!File.Exists(path)||new FileInfo(path).Length>256)return "27180";
                string text=File.ReadAllText(path,Encoding.UTF8).Trim();return text.StartsWith("Port=",StringComparison.Ordinal)?Port(text.Substring(5)):"27180";
            } catch(InvalidDataException){return "27180";}catch(IOException){return "27180";}catch(UnauthorizedAccessException){return "27180";}
        }
        public static void SaveHostPort(string directory,string text) {
            string port;try{port=Port(text);}catch(InvalidDataException){return;}
            try {Directory.CreateDirectory(directory);string path=Path.Combine(directory,"DnoCoop.Host.ini");string content="Port="+port+"\n";
                if(File.Exists(path)&&new FileInfo(path).Length<=256&&File.ReadAllText(path,Encoding.UTF8)==content)return;
                string pending=path+".pending";File.WriteAllText(pending,content,new UTF8Encoding(false));File.Copy(pending,path,true);File.Delete(pending);
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
        public static string RewriteTunnel(string content,string port) {
            port=Port(port);const string pattern=@"(?m)^[ \t]*localPort[ \t]*=[ \t]*[0-9]+[ \t]*(?:#[^\r\n]*)?\r?$";
            if(Regex.Matches(content,pattern).Count!=1)throw new InvalidDataException("互联网隧道必须有且只有一个 localPort。");
            return Regex.Replace(content,pattern,"localPort = "+port);
        }
        public static void DrawRoomDetails(CooperativeNativePage page,string address,string port,bool require,int relayPort) {
            page.Label("本地监听 UDP："+address+":"+port);
            page.Label(require?"需要六位加入码（房主已开启校验）":"免加入码：直连只需 IP 和端口");
            if(relayPort>0)page.Label("互联网外部 UDP 端口："+relayPort+"（房间列表自动填写）");
        }
    }
}
