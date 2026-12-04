using System;
using System.Net.Security;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Viking.Servers.Tls;

namespace Viking.GrpcSectionCorrectionService
{
    /// <summary>
    /// Kestrel host. Docker binds HTTPS :443 and a loopback-only :80 for the in-container correction-menu.
    /// <c>menu</c> as the first argument runs <see cref="CorrectionMenu"/> instead.
    /// </summary>
    public class Program
    {
        public static void Main(string[] args)
        {
            // "menu" runs the console client of the already-running service instead of starting a second host.
            if (args.Length > 0 && args[0].Equals("menu", StringComparison.OrdinalIgnoreCase))
            {
                Environment.Exit(CorrectionMenu.RunConsoleAsync(args[1..]).GetAwaiter().GetResult());
                return;
            }

            // Release builds strip Trace/Debug; Console keeps the version visible without a debugger.
            Console.WriteLine($"GrpcSectionCorrectionService starting, service_version={RebuildStatusStore.ServiceVersion}");
            CreateHostBuilder(args).Build().Run();
        }

        public static IHostBuilder CreateHostBuilder(string[] args) =>
            Host.CreateDefaultBuilder(args)
                .ConfigureWebHostDefaults(webBuilder =>
                {
                    webBuilder.ConfigureKestrel((context, options) =>
                    {
                        if (context.Configuration.GetValue("Kestrel:UseDockerPorts", false))
                        {
                            // Loopback only: reachable by a process in the container (correction-menu), never
                            // from the host or the network, even if a port were published.
                            options.ListenLocalhost(80, listen => listen.Protocols = HttpProtocols.Http2);
                            // KestrelTlsCertificate sends fullchain.pem as written (Servers/Shared).
                            SslStreamCertificateContext tls = KestrelTlsCertificate.TryLoad(
                                context.Configuration["SSL_CERT_PATH"],
                                context.Configuration["SSL_KEY_PATH"]);
                            if (tls is null)
                            {
                                Console.WriteLine(
                                    "SSL certificate files not found; not serving until certbot enrolls (loopback port 80 only).");
                                return;
                            }

                            Console.WriteLine(
                                $"HTTPS uses {tls.TargetCertificate.Subject} (expires {tls.TargetCertificate.NotAfter:u}) with {tls.IntermediateCertificates.Count} intermediate certificate(s).");

                            options.ListenAnyIP(443, listen =>
                            {
                                listen.Protocols = HttpProtocols.Http1AndHttp2;
                                listen.UseHttpsWithFullChain(tls);
                            });
                            return;
                        }

                        options.ConfigureEndpointDefaults(listen =>
                        {
                            listen.Protocols = HttpProtocols.Http1AndHttp2;
                        });
                    });
                    webBuilder.UseStartup<Startup>();
                });
    }
}
