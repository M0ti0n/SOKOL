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
                    ? $"Vrata {web.Port} že uporablja drug program. Zaženi »sudo sokol setup« in izberi druga."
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
        c.Response.Headers.CacheControl = "no-store";
        c.Response.Headers.XContentTypeOptions = "nosniff";
        int code;
        byte[]? answer = null;
        try
        {
            string path = r.Path.Value ?? "";
            if (r.Headers.ContainsKey("Origin") || !Linux.Near(c.Connection.RemoteIpAddress)) code = 403;
            else if (!Web.Known(path)) code = 404;
            else if (r.Method != "POST") { c.Response.Headers.Allow = "POST"; code = 405; }
            else
            {
                using var late = new CancellationTokenSource(TimeSpan.FromSeconds(Web.MostSeconds));
                using var _ = late.Token.Register(c.Abort);
                var body = await Web.Read(r.Body, r.ContentLength ?? -1);
                late.CancelAfter(Timeout.Infinite);
                (code, answer) = body == null ? (413, null) : web.Work(path, n => r.Headers.TryGetValue(n, out var v) ? v.ToString() : null, body);
            }
        }
        catch (Microsoft.AspNetCore.Http.BadHttpRequestException e) { code = e.StatusCode; }
        catch (Exception e) when (e is IOException or OperationCanceledException) { return; }       // the other side has gone, or was too slow
        catch (Exception e) { Log.Info($"Iskanje: nepričakovana napaka: {e.GetType().Name}: {e.Message}"); (code, answer) = (500, null); }

        c.Response.StatusCode = code;
        c.Response.ContentLength = answer?.Length ?? 0;
        if (answer?.Length > 0)
        {
            c.Response.ContentType = "application/json; charset=utf-8";
            try { await c.Response.Body.WriteAsync(answer); }
            catch (Exception e) when (e is IOException or OperationCanceledException) { }
        }
    }
}
#endif
