#if LINUX
using System.Net;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Transport.Sockets;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Sokol;

/// <summary>
/// The port for the search on Linux. HttpListener cannot be used there: it opens the port a moment before it is ready, and a request in that moment ends the whole program
/// (seen in one of 25 starts, .NET 10.0.16). Kestrel is used bare: no settings from files or variables, no log, only this one port and plain http.
/// </summary>
sealed class LinuxWeb(Web web) : IHttpApplication<HttpContext>
{
    public static void Run(Web web)
    {
        double wait = 5;
        while (!App.Stopping.IsCancellationRequested)
        {
            var o = new KestrelServerOptions { AddServerHeader = false };
            o.Limits.MaxConcurrentConnections = Web.MostOpen;
            o.Limits.MaxRequestBodySize = Web.MostBody + 1;    // one more, so that "too long" is said by the same place as on Windows
            o.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(Web.MostSeconds);
            o.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(120);
            o.Listen(IPAddress.Any, web.Port, l => l.Protocols = HttpProtocols.Http1);
            var log = NullLoggerFactory.Instance;
            using var server = new KestrelServer(Options.Create(o), new SocketTransportFactory(Options.Create(new SocketTransportOptions()), log), log);
            try
            {
                server.StartAsync(new LinuxWeb(web), App.Stopping).GetAwaiter().GetResult();
                web.Trouble.Over();
                Log.Info($"Iskanje odgovarja na vratih {web.Port}.");
                App.Stopping.WaitHandle.WaitOne();
                using var soon = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                server.StopAsync(soon.Token).GetAwaiter().GetResult();
                return;
            }
            catch (OperationCanceledException) { return; }
            catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException)
            {
                web.Trouble.Say(e.InnerException is AddressInUseException
                    ? $"Vrata {web.Port} že uporablja drug program. Drugo številko izbere ukaz, na primer: sudo sokol setup {web.Port + 100}"
                    : $"Iskanje na vratih {web.Port} ne dela: {e.Message}");
            }
            App.Sleep(wait);
            wait = Math.Min(wait * 2, 300);
        }
    }

    public HttpContext CreateContext(IFeatureCollection features) => new DefaultHttpContext(features);
    public void DisposeContext(HttpContext c, Exception? e) { }

    /// <summary>The same order of questions as in Web.Serve for Windows.</summary>
    public async Task ProcessRequestAsync(HttpContext c)
    {
        var r = c.Request;
        Web.Out o;
        try
        {
            string path = r.Path.Value ?? "";
            string? Header(string n) => r.Headers.TryGetValue(n, out var v) ? v.ToString() : null;
            // Over https every request comes from Caddy on this server, which says whose it is. Only this server is believed.
            var from = c.Connection.RemoteIpAddress;
            bool here = from != null && IPAddress.IsLoopback(from.IsIPv4MappedToIPv6 ? from.MapToIPv4() : from), secure = here && Header("X-Forwarded-Proto") == "https";
            if (here && Header("X-Forwarded-For") is { } whose) from = IPAddress.TryParse(whose.Split(',')[^1].Trim(), out var real) ? real : null;
            if (!Linux.Near(from)) o = new(403);
            else if (Web.Before(r.Method, path, Header, secure) is { } done) o = done;
            else
            {
                using var late = new CancellationTokenSource(TimeSpan.FromSeconds(Web.MostSeconds));
                using var _ = late.Token.Register(c.Abort);
                var body = await Web.Read(r.Body, r.ContentLength ?? -1);
                late.CancelAfter(Timeout.Infinite);
                o = body == null ? new(413) : web.Work(path, Header, body, from);
            }
        }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException e) { o = new(e.StatusCode); }
        catch (Exception e) when (e is IOException or OperationCanceledException) { return; }       // the other side has gone, or was too slow
        catch (Exception e) { Log.Info($"Iskanje: nepričakovana napaka: {e.GetType().Name}: {e.Message}"); o = new(500); }

        c.Response.StatusCode = o.Code;
        foreach (var (name, value) in Web.Headers(o)) c.Response.Headers[name] = value;
        var answer = o.Body;
        c.Response.ContentLength = answer?.Length ?? 0;
        if (answer?.Length > 0)
        {
            c.Response.ContentType = o.Type;
            try { await c.Response.Body.WriteAsync(answer); }
            catch (Exception e) when (e is IOException or OperationCanceledException) { }
        }
    }
}
#endif
