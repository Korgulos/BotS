using BepInEx;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime;
using UnityEngine;
using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Diagnostics;

namespace SwgohInspector;
[BepInPlugin("local.swgoh.external-inspector", "SWGoH External Inspector", "0.32.0")]
public class Plugin : BasePlugin
{
    internal static readonly ConcurrentQueue<Job> Jobs = new();
    internal static int Pending;
    private LocalServer? server;
    public override void Load()
    {
        AddComponent<InspectorBehaviour>();
        server = new LocalServer(Dispatch,mutationDispatch:DispatchMutation);
        server.Start();
        Log.LogInfo("External inspector ready: " + server.Url);
        File.WriteAllText(Path.Combine(Paths.BepInExRootPath, "external-inspector-url.txt"), server.Url);
    }
    internal static Task<string> Dispatch(string route)=>Enqueue(route,null);
    internal static Task<string> DispatchMutation(string route,string body)=>Enqueue(route,body);
    private static Task<string> Enqueue(string route,string? body)
    {
        if (Interlocked.Increment(ref Pending) > 8)
        {
            Interlocked.Decrement(ref Pending);
            return Task.FromResult(JsonSerializer.Serialize(new { error = "Too many pending requests" }));
        }
        var job = new Job(route,body);
        Jobs.Enqueue(job);
        return job.Result.Task;
    }
    public override bool Unload()
    {
        server?.Dispose();
        return true;
    }
}
internal class Job
{
    public readonly string Route;
    public readonly DateTime Expires = DateTime.UtcNow.AddSeconds(4);
    public readonly TaskCompletionSource<string> Result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public readonly string? Body;
    public Job(string route,string? body=null) { Route = route;Body=body; }
}
public class InspectorBehaviour : MonoBehaviour
{
    public InspectorBehaviour(IntPtr pointer) : base(pointer) { purchases.Succeeded+=q=>http.MarkShipmentPurchased(q.Shop,q.ItemId,q.Refresh);claims=new(new GameInboxClaimGateway(http.InboxState));claims.Succeeded+=q=>http.InboxState.RemoveClaimed(q.InternalId); }
    private readonly Dictionary<int, GameObject> objects = new();
    private DateTime scanTime;
    private readonly HttpMonitor http = new();
    private readonly PurchaseCoordinator purchases=new(new GameShipmentGateway());
    private readonly InboxClaimCoordinator claims;
    private readonly EnergyClaimCoordinator energyClaims=new(new GameEnergyClaimGateway());
    public void Update()
    {
        http.Tick();
        if (!Plugin.Jobs.TryDequeue(out var job)) return;
        Interlocked.Decrement(ref Plugin.Pending);
        if (job.Result.Task.IsCompleted) return;
        if (DateTime.UtcNow > job.Expires) { job.Result.TrySetResult("{\"error\":\"Request expired; retry while game is running\"}"); return; }
        try { job.Result.TrySetResult(JsonSerializer.Serialize(job.Body==null?Handle(job.Route):Mutate(job.Route,job.Body))); }
        catch (Exception ex) { job.Result.TrySetResult(JsonSerializer.Serialize(new { error = ex.GetBaseException().Message })); }
    }
    private object Mutate(string route,string body)
    {
        using var document=JsonDocument.Parse(body);var data=document.RootElement;
        string Text(string name)=>data.GetProperty(name).GetString()??"";
        if(route=="/api/session/check")return SessionCheck.Run(data.GetProperty("confirmed").GetBoolean());
        if(route=="/api/session/auth-export")return SessionCapture.ExportAuthResearch(data.GetProperty("confirmed").GetBoolean());
        if(route=="/api/session/export")return SessionCapture.Export(data.GetProperty("confirmed").GetBoolean());
        if(route=="/api/energy/claim/prepare")return energyClaims.Prepare();
        if(route=="/api/energy/claim/commit")return energyClaims.Commit(Text("token"),data.GetProperty("confirmed").GetBoolean());
        if(route=="/api/inbox/claim/prepare")return claims.Prepare(Text("reference"));
        if(route=="/api/inbox/claim/commit")return claims.Commit(Text("token"),data.GetProperty("confirmed").GetBoolean());
        if(route=="/api/purchase/prepare")return purchases.Prepare(Text("shop"),Text("itemId"),Text("reward"),data.GetProperty("quantity").GetInt32(),Text("currency"),data.GetProperty("price").GetInt32());
        if(route=="/api/purchase/commit")return purchases.Commit(Text("token"),data.GetProperty("confirmed").GetBoolean());
        return new {error="Unknown mutation"};
    }
    private object Handle(string route)
    {
        var uri = new Uri("http://localhost" + route);
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2)).ToDictionary(x => x[0], x => x.Length == 2 ? Uri.UnescapeDataString(x[1]) : "");
        int GetInt(string key) => query.TryGetValue(key, out var value) && int.TryParse(value, out var n) ? n : 0;
        if (uri.AbsolutePath == "/api/session/check/status") return SessionCheck.Status();
        if (uri.AbsolutePath == "/api/session/diagnostics") return SessionCapture.Diagnostics();
        if (uri.AbsolutePath == "/api/energy") return energyClaims.Snapshot();
        if (uri.AbsolutePath == "/api/energy/claim/status") return energyClaims.Status(query.GetValueOrDefault("token")??"");
        if (uri.AbsolutePath == "/api/purchase/controllers") return GameShipmentGateway.Controllers();
        if (uri.AbsolutePath == "/api/inbox/claim/status") return claims.Status(query.GetValueOrDefault("token")??"");
        if (uri.AbsolutePath == "/api/purchase/status") return purchases.Status(query.GetValueOrDefault("token")??"");
        if (uri.AbsolutePath == "/api/wire-schema") return WireSchemaReader.Read(query.GetValueOrDefault("type")??"");
        if (uri.AbsolutePath == "/api/rpc-schema") return new { schema=RpcSchemaCatalog.Find(query.GetValueOrDefault("service"),query.GetValueOrDefault("operation")) };
        if (uri.AbsolutePath == "/api/territory") return http.TerritorySnapshot();
        if (uri.AbsolutePath == "/api/inventory") return http.InventoryState.Snapshot();
        if (uri.AbsolutePath == "/api/inbox") return http.InboxSnapshot();
        if (uri.AbsolutePath == "/api/shipments") return http.ShipmentsSnapshot();
        if (uri.AbsolutePath == "/api/http-detail") return http.Detail(GetInt("id"));
        if (uri.AbsolutePath == "/api/http") return http.Snapshot(GetInt("enabled") == 1);
        if (uri.AbsolutePath == "/api/tree") return Scan();
        if (uri.AbsolutePath != "/api/object") return new { error = "Unknown endpoint" };
        int id = GetInt("id");
        if (!objects.TryGetValue(id, out var go) || !go) return new { error = "Object no longer exists; refresh the tree" };
        var transform = go.transform;
        var components = new List<object>();
        foreach (var raw in go.GetComponents(Il2CppType.Of<Component>()))
        {
            if (!raw) continue;
            var nativeType = raw.GetIl2CppType();
            var typeName = nativeType.FullName;
            var fields = new List<object>();
            // Read generated IL2CPP field accessors, never arbitrary property/method getters.
            var managedType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType(typeName, false)).FirstOrDefault(t => t != null);
            if (managedType != null)
            {
                var wrapped = raw.TryCastTo(managedType);
                if (wrapped != null)
                foreach (var prop in managedType.GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Take(150))
                {
                    if (!Scalar(prop.PropertyType) || prop.GetIndexParameters().Length != 0 || prop.GetMethod == null) continue;
                    if (managedType.GetField("NativeFieldInfoPtr_" + prop.Name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static) == null) continue;
                    try { fields.Add(new { name = prop.Name, type = prop.PropertyType.Name, value = Short(prop.GetValue(wrapped)) }); }
                    catch (Exception ex) { fields.Add(new { name = prop.Name, type = prop.PropertyType.Name, value = "Unavailable: " + ex.GetBaseException().Message }); }
                }
            }
            components.Add(new { type = typeName, fields });
        }
        return new { id, name = go.name, active = go.activeSelf, activeInHierarchy = go.activeInHierarchy, layer = go.layer,
            position = Vec(transform.position), localPosition = Vec(transform.localPosition), rotation = Vec(transform.eulerAngles), scale = Vec(transform.localScale),
            components, updated = DateTime.UtcNow.ToString("O") };
    }
    private object Scan()
    {
        var timer = Stopwatch.StartNew();
        objects.Clear();
        var rows = new List<object>();
        var scenes = new Dictionary<int,string>();
        int failures = 0;
        bool truncated = false;
        foreach (var raw in Resources.FindObjectsOfTypeAll(Il2CppType.Of<GameObject>()))
        {
            if (!raw) continue;
            if (rows.Count >= 15000) { truncated = true; break; }
            try
            {
                var go = raw.Cast<GameObject>();
                var scene = go.scene;
                if (!scene.IsValid()) continue; // omit prefabs and unloaded asset objects
                int id = go.GetInstanceID();
                int handle = scene.handle;
                var parent = go.transform.parent;
                int parentId = parent ? parent.gameObject.GetInstanceID() : 0;
                objects[id] = go;
                string sceneName = scene.name ?? "Unnamed scene";
                scenes[handle] = sceneName;
                rows.Add(new { id, parent = parentId, scene = handle, name = go.name, active = go.activeInHierarchy });
            }
            catch { failures++; }
        }
        scanTime = DateTime.UtcNow;
        return new { objects = rows, scenes = scenes.Select(x => new { id = x.Key, name = x.Value }), truncated, failures, elapsedMs = timer.ElapsedMilliseconds, updated = scanTime.ToString("O") };
    }
    private static bool Scalar(Type t) => t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal);
    private static string Short(object? value) { var s = value?.ToString() ?? "null"; return s.Length > 1000 ? s[..1000] + "…" : s; }
    private static object Vec(Vector3 v) => new { x = v.x, y = v.y, z = v.z };
}
internal static class CastHelper
{
    internal static object? TryCastTo(this Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase component, Type type)
    {
        try { return Activator.CreateInstance(type, new object[] { component.Pointer }); }
        catch { return null; }
    }
}
