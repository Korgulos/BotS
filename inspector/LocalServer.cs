using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Security.Cryptography;
using System.IO.Compression;

namespace SwgohInspector;
internal sealed class LocalServer : IDisposable
{
    private readonly TcpListener listener;
    private readonly Func<string,Task<string>> dispatch;
    private readonly Func<string,string,Task<string>>? mutationDispatch;
    private readonly CancellationTokenSource stop = new();
    private readonly SemaphoreSlim slots = new(8);
    private readonly string key = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
    private readonly string html;
    private readonly Dictionary<string, byte[]> modPortraits = new(StringComparer.Ordinal);
    private Task? loop;
    private int port;
    internal string Url => $"http://127.0.0.1:{port}/#{key}";
    internal LocalServer(Func<string,Task<string>> dispatch, int listenPort = 18181,Func<string,string,Task<string>>? mutationDispatch=null)
    {
        this.dispatch = dispatch;this.mutationDispatch=mutationDispatch;
        listener = new TcpListener(IPAddress.Loopback, listenPort);
        using var resource = typeof(LocalServer).Assembly.GetManifestResourceStream("Inspector.index.html")!;
        using var reader = new StreamReader(resource);
        using var panelResource=typeof(LocalServer).Assembly.GetManifestResourceStream("Inspector.shipments-panel.js")!;
        using var panelReader=new StreamReader(panelResource);
        using var battleResource=typeof(LocalServer).Assembly.GetManifestResourceStream("Inspector.battle-panel.js")!;
        using var battleReader=new StreamReader(battleResource);
        using var energyResource=typeof(LocalServer).Assembly.GetManifestResourceStream("Inspector.energy-panel.js")!;
        using var energyReader=new StreamReader(energyResource);
        html = reader.ReadToEnd().Replace("<!--SHIPMENT_SCRIPT-->","<script>"+panelReader.ReadToEnd()+"</script>").Replace("<!--BATTLE_SCRIPT-->","<script>"+battleReader.ReadToEnd()+"</script>").Replace("<!--ENERGY_SCRIPT-->","<script>"+energyReader.ReadToEnd()+"</script>");
        using var portraitResource = typeof(LocalServer).Assembly.GetManifestResourceStream("Inspector.mod-portraits.zip")!;
        using var portraits = new ZipArchive(portraitResource, ZipArchiveMode.Read);
        foreach (var entry in portraits.Entries)
        {
            using var source = entry.Open();
            using var bytes = new MemoryStream();
            source.CopyTo(bytes);
            modPortraits.Add("/mod-portraits/" + entry.Name, bytes.ToArray());
        }
    }
    internal void Start()
    {
        listener.Start(8);
        port = ((IPEndPoint)listener.LocalEndpoint).Port;
        loop = Task.Run(Accept);
    }
    private async Task Accept()
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync();
                if (!slots.Wait(0)) { client.Dispose(); continue; }
                _ = Task.Run(async () => { try { await Serve(client); } finally { client.Dispose(); slots.Release(); } });
            }
            catch (Exception) when (stop.IsCancellationRequested) { break; }
        }
    }
    private async Task Serve(TcpClient client)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
        deadline.CancelAfter(TimeSpan.FromSeconds(8));
        var ct = deadline.Token;
        try
        {
            using var stream = client.GetStream();
            var bytes = new List<byte>();
            var one = new byte[1];
            while (bytes.Count < 8192)
            {
                if (await stream.ReadAsync(one.AsMemory(),ct) == 0) return;
                bytes.Add(one[0]);
                int n=bytes.Count;
                if (n>=4 && bytes[n-4]==13 && bytes[n-3]==10 && bytes[n-2]==13 && bytes[n-1]==10) break;
            }
            if (bytes.Count >= 8192) { await Reply(stream,431,"text/plain","Header too large",ct); return; }
            var lines = Encoding.ASCII.GetString(bytes.ToArray()).Split("\r\n");
            var first = lines[0].Split(' ');
            if(first.Length!=3||(first[0]!="GET"&&first[0]!="POST")){await Reply(stream,405,"text/plain","Unsupported method",ct);return;}
            bool post=first[0]=="POST";
            bool mutationRoute=first[1] is "/api/session/check" or "/api/session/export" or "/api/session/auth-export" or "/api/purchase/prepare" or "/api/purchase/commit" or "/api/inbox/claim/prepare" or "/api/inbox/claim/commit" or "/api/energy/claim/prepare" or "/api/energy/claim/commit" or "/api/mod-layouts/save" or "/api/mod-layouts/preview" or "/api/mod-layouts/restore/prepare" or "/api/mod-layouts/restore/commit" or "/api/territory/command";
            if((post&&(!mutationRoute||mutationDispatch==null))||(!post&&mutationRoute)){await Reply(stream,405,"text/plain","Method not allowed",ct);return;}
            var headers = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1)) { int colon=line.IndexOf(':'); if(colon>0) headers[line[..colon].Trim()]=line[(colon+1)..].Trim(); }
            string host=$"127.0.0.1:{port}";
            if (!headers.TryGetValue("Host",out var actualHost) || actualHost != host) { await Reply(stream,403,"text/plain","Invalid host",ct); return; }
            if (headers.TryGetValue("Origin",out var origin) && origin != "http://"+host) { await Reply(stream,403,"text/plain","Invalid origin",ct); return; }
            var route=first[1];
            if (route == "/" || route.StartsWith("/?")) { await Reply(stream,200,"text/html; charset=utf-8",html,ct); return; }
            if (modPortraits.TryGetValue(route,out var portrait)) { await Reply(stream,200,"image/webp",portrait,ct); return; }
            if (!route.StartsWith("/api/")) { await Reply(stream,404,"text/plain","Not found",ct); return; }
            if (!headers.TryGetValue("X-Inspector-Key",out var supplied) || !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(key),Encoding.UTF8.GetBytes(supplied)))
            { await Reply(stream,403,"application/json","{\"error\":\"Open the URL from external-inspector-url.txt\"}",ct); return; }
            string result;
            if(post)
            {
                if(!headers.TryGetValue("Origin",out var postOrigin)||postOrigin!="http://"+host){await Reply(stream,403,"text/plain","Origin required",ct);return;}
                if(headers.ContainsKey("Transfer-Encoding")||!headers.TryGetValue("Content-Type",out var media)||media.Split(';')[0].Trim()!="application/json"||!headers.TryGetValue("Content-Length",out var length)||!int.TryParse(length,out int size)||size<2||size>4096)
                {await Reply(stream,400,"text/plain","Expected bounded JSON body",ct);return;}
                var body=new byte[size];int offset=0;
                while(offset<size){int read=await stream.ReadAsync(body.AsMemory(offset),ct);if(read==0)return;offset+=read;}
                result=await mutationDispatch!(route,Encoding.UTF8.GetString(body)).WaitAsync(TimeSpan.FromSeconds(4),ct);
            }
            else result=await dispatch(route).WaitAsync(TimeSpan.FromSeconds(4),ct);
            await Reply(stream,200,"application/json; charset=utf-8",result,ct);
        }
        catch (TimeoutException) { }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        catch (SocketException) { }
    }
    private static Task Reply(NetworkStream stream,int status,string type,string text,CancellationToken ct) =>
        Reply(stream,status,type,Encoding.UTF8.GetBytes(text),ct);
    private static async Task Reply(NetworkStream stream,int status,string type,byte[] body,CancellationToken ct)
    {
        string header=$"HTTP/1.1 {status} Response\r\nContent-Type: {type}\r\nContent-Length: {body.Length}\r\nConnection: close\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'self'; script-src 'unsafe-inline'; style-src 'unsafe-inline'; connect-src 'self'; img-src 'self' data:; frame-ancestors 'none'; base-uri 'none'\r\n\r\n";
        await stream.WriteAsync(Encoding.ASCII.GetBytes(header).AsMemory(),ct);
        await stream.WriteAsync(body.AsMemory(),ct);
    }
    public void Dispose() { stop.Cancel(); listener.Stop(); }
}
