using System.IO;
using System.Windows;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Hosting;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

internal static class Desktop
{
    [STAThread]
    static int Main()
    {
        using var instance = new Mutex(true, @"Local\EnLer.Desktop", out var first);
        if (!first)
        {
            MessageBox.Show("EnLer уже відкрито.", "EnLer");
            return 0;
        }
        try
        {
            var app = new Application();
            var root = AppContext.BaseDirectory;
            var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EnLer");
            var test = Environment.GetEnvironmentVariable("ENLER_DESKTOP_TEST_DIR");
            if (!string.IsNullOrEmpty(test)) data = Path.GetFullPath(test);
            Directory.CreateDirectory(data);
            var repo = new DirectoryInfo(root);
            while (repo != null && !File.Exists(Path.Combine(repo.FullName, "src", "EnLer.Api", "EnLer.Api.csproj")))
                repo = repo.Parent;
            var db = repo != null && test == null
                ? Path.Combine(repo.FullName, "src", "EnLer.Api", "enler.db")
                : Path.Combine(data, "enler.db");
            var address = new Uri("http://127.0.0.1:5188/");
            var server = Task.Run(async () =>
            {
                var builder = WebApplication.CreateBuilder(new WebApplicationOptions
                {
                    ContentRootPath = root,
                    WebRootPath = Path.Combine(root, "wwwroot")
                });
                builder.WebHost.UseUrls(address.AbsoluteUri);
                builder.Configuration["ConnectionStrings:DefaultConnection"] =
                    new SqliteConnectionStringBuilder { DataSource = db }.ToString();
                return await EnlerHost.BuildAsync(builder);
            }).GetAwaiter().GetResult();
            try
            {
                Task.Run(() => server.StartAsync()).GetAwaiter().GetResult();
                return app.Run(new Shell(data, address));
            }
            finally
            {
                Task.Run(async () =>
                {
                    await using (server)
                        await server.StopAsync(TimeSpan.FromSeconds(6));
                }).GetAwaiter().GetResult();
                SqliteConnection.ClearAllPools();
            }
        }
        catch (Exception e)
        {
            MessageBox.Show(e.GetBaseException().Message, "Помилка EnLer", MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }
}

internal sealed class Shell : Window
{
    readonly WebView2 browser = new();
    readonly string settings;
    readonly TaskCompletionSource exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
    bool closing, disposed;
    Task? initialization;
    record Placement(double X, double Y, double Width, double Height, bool Maximized);

    public Shell(string data, Uri address)
    {
        Title = "EnLer";
        Width = 1180;
        Height = 800;
        MinWidth = 400;
        MinHeight = 360;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        settings = Path.Combine(data, "window.json");
        try
        {
            if (File.Exists(settings) && JsonSerializer.Deserialize<Placement>(File.ReadAllText(settings)) is {} p
                && p.Width >= MinWidth && p.Height >= MinHeight
                && p.X >= SystemParameters.VirtualScreenLeft && p.Y >= SystemParameters.VirtualScreenTop
                && p.X + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
                && p.Y + 60 < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = p.X;
                Top = p.Y;
                Width = p.Width;
                Height = p.Height;
                if (p.Maximized) WindowState = WindowState.Maximized;
            }
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { }
        Content = browser;
        Loaded += async (_, _) =>
        {
            try { await (initialization = InitializeBrowser(data, address)); }
            catch (Exception e)
            {
                if (closing) return;
                MessageBox.Show(this, e.Message, "Помилка WebView2");
                Close();
            }
        };
        Closing += async (_, e) =>
        {
            if (disposed) return;
            e.Cancel = true;
            if (closing) return;
            closing = true;
            var bounds = RestoreBounds;
            try
            {
                File.WriteAllText(settings, JsonSerializer.Serialize(new Placement(bounds.X, bounds.Y,
                    bounds.Width, bounds.Height, WindowState == WindowState.Maximized)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            Hide();
            await Task.Yield();
            try
            {
                if (initialization != null) await Task.WhenAny(initialization, Task.Delay(3000));
                var started = browser.CoreWebView2 != null;
                browser.Dispose();
                if (started) await Task.WhenAny(exited.Task, Task.Delay(3000));
            }
            finally
            {
                disposed = true;
                Close();
            }
        };
    }

    async Task InitializeBrowser(string data, Uri address)
    {
        var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(data, "WebView2"));
        if (closing) return;
        environment.BrowserProcessExited += (_, _) => exited.TrySetResult();
        await browser.EnsureCoreWebView2Async(environment);
        if (closing) return;
        var core = browser.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreDevToolsEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.NavigationStarting += (_, e) => e.Cancel = !address.IsBaseOf(new Uri(e.Uri));
        browser.Source = address;
    }
}
