using System.Text.RegularExpressions;
namespace SwgohInspector;
internal static class MessageMetadata
{
    internal static string? Identifier(string? value)
        => value!=null && Regex.IsMatch(value,@"^[A-Za-z_][A-Za-z0-9_.]{0,119}$") ? value : null;
    internal static string? MediaType(string? value)
    {
        string? type=value?.Split(';',2)[0].Trim().ToLowerInvariant();
        return type!=null&&Regex.IsMatch(type,@"^[a-z0-9.+-]{1,40}/[a-z0-9.+-]{1,60}$")?type:null;
    }
    internal static string Format(byte[] prefix,int? size,string? contentType)
    {
        if(size==null)return "unavailable";
        if(size==0)return "empty";
        if(prefix.Length>=2&&prefix[0]==0x1f&&prefix[1]==0x8b)return "gzip";
        if(prefix.Length>=2&&(prefix[0]&15)==8&&((prefix[0]<<8)+prefix[1])%31==0)return "zlib";
        if(contentType!=null&&(contentType.Contains("protobuf")||contentType.Contains("proto+")))return "protobuf (Content-Type)";
        int i=0;
        if(prefix.Length>=3&&prefix[0]==0xef&&prefix[1]==0xbb&&prefix[2]==0xbf)i=3;
        while(i<prefix.Length&&(prefix[i]==32||prefix[i]==9||prefix[i]==10||prefix[i]==13))i++;
        if(i<prefix.Length&&(prefix[i]=='{'||prefix[i]=='['))return "JSON-like";
        if(contentType!=null&&contentType.Contains("json"))return "JSON (Content-Type)";
        if(contentType!=null&&contentType.StartsWith("text/"))return "text (Content-Type)";
        return "binary / unknown";
    }
}
