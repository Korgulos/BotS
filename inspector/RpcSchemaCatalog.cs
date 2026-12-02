using System.Text.Json;
namespace SwgohInspector;
internal static class RpcSchemaCatalog
{
    private static readonly Dictionary<string,JsonElement> schemas=Load();
    private static Dictionary<string,JsonElement> Load()
    {
        using var resource=typeof(RpcSchemaCatalog).Assembly.GetManifestResourceStream("Inspector.RpcSchemas.json")!;
        using var document=JsonDocument.Parse(resource);
        var result=new Dictionary<string,JsonElement>();
        foreach(var row in document.RootElement.EnumerateArray())
            result[row.GetProperty("service").GetString()+"."+row.GetProperty("operation").GetString()]=row.Clone();
        return result;
    }
    internal static object? TypeNames(string? service,string? operation)
    {
        var schema=Find(service,operation);
        return schema.HasValue?new {requestType=schema.Value.GetProperty("requestType").GetString(),responseType=schema.Value.GetProperty("responseType").GetString()}:null;
    }
    internal static JsonElement? Find(string? service,string? operation)
        => schemas.TryGetValue(service+"."+operation,out var schema)?schema:null;
}
