using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace SaveToolManager
{
    public enum ReleaseCheckState { NotChecked, Checking, Current, Available, NoRelease, Unavailable, RateLimited }
    public sealed class ReleaseCheckResult
    {
        public ReleaseCheckState state;
        public string version;
        public ReleaseFailure failure;
        public int retrySeconds=900;
    }
    public static class SaveToolReleases
    {
        public const string Endpoint="https://api.github.com/repos/Phoenixx1202/Save-Tool-Manager/releases/latest";
        public const string ReleasesPage="https://github.com/Phoenixx1202/Save-Tool-Manager/releases";
        public const int MaxResponseBytes=256*1024;
        // Accept padded PS5 versions and the equivalent legacy short form.
        static readonly Regex VersionPattern=new Regex(@"^[vV]?([0-9]{1,2})\.([0-9]{1,3})(?:\.([0-9]{1,3}))?$",RegexOptions.CultureInvariant);
        public static bool TryVersion(string text,out Version version)
        {
            version=null;if(string.IsNullOrEmpty(text)||text.Length>16)return false;
            var match=VersionPattern.Match(text);if(!match.Success||match.Length!=text.Length)return false;
            version=new Version(int.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture),int.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture),match.Groups[3].Success?int.Parse(match.Groups[3].Value,CultureInfo.InvariantCulture):0);
            return true;
        }
        public static string DisplayVersion(string text)
        {
            Version v;return TryVersion(text,out v)?string.Format(CultureInfo.InvariantCulture,"{0}.{1:000}.{2:000}",v.Major,v.Minor,v.Build):"—";
        }
        public static ReleaseCheckResult Evaluate(long http,string json,string installed,string retryAfter=null)
        {
            var result=new ReleaseCheckResult{state=ReleaseCheckState.Unavailable,retrySeconds=300};
            if(http==404){result.state=ReleaseCheckState.NoRelease;result.retrySeconds=900;return result;}
            if(http==403||http==429){int delay;result.state=ReleaseCheckState.RateLimited;result.retrySeconds=int.TryParse(retryAfter,NumberStyles.None,CultureInfo.InvariantCulture,out delay)?Math.Max(3600,Math.Min(86400,delay)):3600;return result;}
            Version current,remote;
            if(http!=200||!TryVersion(installed,out current)||string.IsNullOrEmpty(json)||json.Length>MaxResponseBytes)return result;
            try{
                using(var input=new StringReader(json))using(var reader=new JsonTextReader(input){MaxDepth=32,DateParseHandling=DateParseHandling.None}){
                    if(!reader.Read()||reader.TokenType!=JsonToken.StartObject)return result;
                    var fields=new HashSet<string>(StringComparer.Ordinal);bool complete=false;
                    while(reader.Read()){
                        if(reader.Depth==1&&reader.TokenType==JsonToken.PropertyName&&!fields.Add((string)reader.Value))return result;
                        if(reader.Depth==0&&reader.TokenType==JsonToken.EndObject){complete=true;break;}
                    }
                    if(!complete||reader.Read())return result;
                    var release=JObject.Parse(json);
                    if(release["draft"]?.Type!=JTokenType.Boolean||release["prerelease"]?.Type!=JTokenType.Boolean)return result;
                    if((bool)release["draft"]||(bool)release["prerelease"]){result.state=ReleaseCheckState.NoRelease;result.retrySeconds=900;return result;}
                    if(release["tag_name"]?.Type!=JTokenType.String||!TryVersion((string)release["tag_name"],out remote))return result;
                    result.version=DisplayVersion((string)release["tag_name"]);
                    result.state=remote.CompareTo(current)>0?ReleaseCheckState.Available:ReleaseCheckState.Current;
                    result.retrySeconds=900;return result;
                }
            }catch(JsonException){return result;}
        }
        public static string StatusText(ReleaseCheckResult result)
        {
            switch(result.state){
                case ReleaseCheckState.Checking:return SaveToolLanguage.Text("Verificando atualizações…");
                case ReleaseCheckState.Current:return SaveToolLanguage.Text("Nenhuma versão mais nova disponível.");
                case ReleaseCheckState.Available:return SaveToolLanguage.Text("Disponível: {0} · GitHub Releases",result.version);
                case ReleaseCheckState.NoRelease:return SaveToolLanguage.Text("Nenhum Release público disponível.");
                case ReleaseCheckState.RateLimited:return SaveToolLanguage.Text("Verificação adiada. Tentaremos novamente.");
                case ReleaseCheckState.Unavailable:
                    if(result.failure==ReleaseFailure.Connection)return SaveToolLanguage.Text("Sem conexão com o GitHub. Tentaremos novamente.");
                    if(result.failure==ReleaseFailure.Timeout)return SaveToolLanguage.Text("A consulta ao GitHub demorou demais. Tentaremos novamente.");
                    if(result.failure==ReleaseFailure.Certificate)return SaveToolLanguage.Text("Falha na conexão segura. Confira a data e a hora do console.");
                    return SaveToolLanguage.Text("Não foi possível verificar atualizações.");
                default:return SaveToolLanguage.Text("Atualizações ainda não verificadas.");
            }
        }
    }
}
