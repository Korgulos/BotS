using System.Text.RegularExpressions;
namespace SwgohInspector;
internal static class UrlRedactor
{
    internal static string Clean(string? raw)
    {
        if(!Uri.TryCreate(raw,UriKind.Absolute,out var uri) || (uri.Scheme!="https"&&uri.Scheme!="http")) return "[URL unavailable]";
        string host=uri.HostNameType==UriHostNameType.IPv6?"["+uri.Host+"]":uri.IdnHost;
        string authority=uri.Scheme+"://"+host+(uri.IsDefaultPort?"":":"+uri.Port);
        bool sensitive=false;
        var parts=uri.AbsolutePath.Split('/');
        for(int i=0;i<parts.Length;i++)
        {
            string decoded=Uri.UnescapeDataString(parts[i]);
            bool redact=sensitive || decoded.Length>40 || Regex.IsMatch(decoded,@"^[a-fA-F0-9-]{24,}$") || decoded.Count(c=>c=='.')==2&&decoded.Length>24;
            sensitive=Regex.IsMatch(decoded,@"^(token|access_token|refresh_token|session|sessionid|auth|password|secret|api_key|apikey)$",RegexOptions.IgnoreCase);
            if(redact)parts[i]="[redacted]";
        }
        string path=string.Join("/",parts);
        string query=string.IsNullOrEmpty(uri.Query)?"":"?"+string.Join("&",uri.Query[1..].Split('&').Take(20).Select(x=>{
            if(!x.Contains('='))return "[redacted]";
            string name=x.Split('=',2)[0];
            if(name.Length>40)name="param";
            return name+"=[redacted]";
        }));
        string result=authority+path+query;
        return result.Length>1500?result[..1500]+"…":result;
    }
}
