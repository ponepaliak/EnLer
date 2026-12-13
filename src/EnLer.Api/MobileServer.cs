using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using QRCoder;

internal sealed class MobileServer(IServiceProvider services, string connection, Backups backups) : IHostedService
{
    const string Cookie = "EnlerPhone";
    readonly SemaphoreSlim gate = new(1);
    readonly object pairing = new();
    byte[]? device;
    WebApplication? host;
    string? url, invite;
    DateTime expires, deviceExpires;
    static string Token() => Convert.ToHexString(RandomNumberGenerator.GetBytes(32));

    string[] Addresses() => NetworkInterface.GetAllNetworkInterfaces()
        .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is NetworkInterfaceType.Wireless80211 or NetworkInterfaceType.Ethernet)
        .SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address)
        .Where(ip => ip.GetAddressBytes() is [10,_,_,_] or [192,168,_,_] or [172,>=16 and <=31,_,_])
        .Select(ip => ip.ToString()).Distinct().Append("127.0.0.1").ToArray();

    object Status()
    {
        lock (pairing)
        {
            var link = invite != null && expires > DateTime.UtcNow ? url + "/#join=" + invite : null;
            var qr = link == null ? null : Convert.ToBase64String(PngByteQRCodeHelper.GetQRCode(link, QRCodeGenerator.ECCLevel.M, 6));
            return new { addresses = Addresses(), url, link, qr, expires, paired = device != null && deviceExpires > DateTime.UtcNow };
        }
    }

    public void MapControl(WebApplication app)
    {
        var group = app.MapGroup("/api/mobile");
        group.AddEndpointFilter(async (ctx,next) =>
        {
            var http = ctx.HttpContext;
            var req = http.Request;
            if (http.Connection.RemoteIpAddress is not {} remote || !IPAddress.IsLoopback(remote) ||
                req.Host.Host is not ("127.0.0.1" or "localhost" or "[::1]") ||
                req.Headers["X-Enler"] != "mobile" ||
                (req.Headers.Origin.Count != 0 && req.Headers.Origin != $"{req.Scheme}://{req.Host}"))
                return Results.StatusCode(403);
            http.Response.Headers.CacheControl = "no-store";
            await gate.WaitAsync(http.RequestAborted);
            try { return await next(ctx); }
            finally { gate.Release(); }
        });
        group.MapGet("", () => Status());
        group.MapPost("/start", async (string address) =>
        {
            if (host != null || !Addresses().Contains(address)) return Results.BadRequest();
            await StartListener(address);
            return Results.Ok(Status());
        });
        group.MapPost("/invite", () =>
        {
            if (host == null) return Results.BadRequest();
            lock (pairing) { invite = Token(); expires = DateTime.UtcNow.AddMinutes(5); }
            return Results.Ok(Status());
        });
        group.MapPost("/revoke", () =>
        {
            lock (pairing) { invite = null; device = null; }
            return Status();
        });
        group.MapPost("/stop", async () => { await Close(); return Status(); });
    }

    async Task StartListener(string address)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = services.GetRequiredService<IWebHostEnvironment>().ContentRootPath,
            WebRootPath = services.GetRequiredService<IWebHostEnvironment>().WebRootPath,
            EnvironmentName = Environments.Production
        });
        builder.Configuration.Sources.Clear();
        builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Parse(address),5191));
        builder.Services.AddDbContext<VocabularyDb>(o => o.UseSqlite(connection));
        builder.Services.AddSingleton(services.GetRequiredService<SeriesWorker>());
        builder.Services.AddSingleton(services.GetRequiredService<TutorQueue>());
        builder.Services.AddSingleton(services.GetRequiredService<ISrsScheduler>());
        builder.Services.AddSingleton(TimeProvider.System);
        var server = builder.Build();
        var origin = $"http://{address}:5191";
        server.Use(async (ctx,next) =>
        {
            var r = ctx.Request;
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers["X-Frame-Options"] = "DENY";
            if (r.Host.Value != $"{address}:5191" ||
                (!HttpMethods.IsGet(r.Method) && r.Headers.Origin != origin))
            { ctx.Response.StatusCode = 403; return; }
            if (r.Path.StartsWithSegments("/api") && !Authorized(r))
            { ctx.Response.StatusCode = 401; return; }
            await next();
        });
        server.MapPost("/pair", (HttpContext ctx) =>
        {
            lock (pairing)
            {
                if (invite == null || expires <= DateTime.UtcNow || ctx.Request.Headers["X-Invite"] != invite)
                    return Results.Unauthorized();
                invite = null;
                var token = Token();
                deviceExpires = DateTime.UtcNow.AddHours(12);
                device = SHA256.HashData(Convert.FromHexString(token));
                ctx.Response.Cookies.Append(Cookie,token,new CookieOptions { HttpOnly=true, SameSite=SameSiteMode.Strict,
                    Path="/", MaxAge=TimeSpan.FromHours(12) });
                return Results.Ok();
            }
        });
        server.MapGet("/api/connected", () => Results.Ok());
        EnlerHost.MapClient(server,backups,true);
        try { await server.StartAsync(); }
        catch { await server.DisposeAsync(); throw; }
        host = server;
        url = origin;
    }

    bool Authorized(HttpRequest request)
    {
        lock (pairing)
        {
            var token = request.Cookies[Cookie];
            return token is { Length:64 } && token.All(Uri.IsHexDigit) && device != null && deviceExpires > DateTime.UtcNow &&
                CryptographicOperations.FixedTimeEquals(SHA256.HashData(Convert.FromHexString(token)),device);
        }
    }

    async Task Close()
    {
        lock (pairing) { invite = null; device = null; }
        if (host == null) return;
        await host.StopAsync(TimeSpan.FromSeconds(3));
        await host.DisposeAsync();
        host = null;
        url = null;
    }

    public Task StartAsync(CancellationToken ct) => Task.CompletedTask;
    public async Task StopAsync(CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try { await Close(); }
        finally { gate.Release(); }
    }
}

