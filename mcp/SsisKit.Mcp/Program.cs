// SSIS Agent Kit MCP server (stdio). Exposes the kit's workflow as tools:
//   ssis_guide, sql_query, ssis_build, ssis_run, ssis_inspect, ssis_write_dtproj
// Options: --hide-example <Name>  (repeatable; hides an embedded example, e.g. for benchmarks)
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace SsisKit.Mcp
{
    static class Program
    {
        static int Main(string[] args)
        {
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "--hide-example") Kit.Hidden.Add(args[i + 1]);
            Builder.StartWarmUp();   // compiler + SSIS warm-up in the background while the agent reads the guide
            RunServer().GetAwaiter().GetResult();
            return 0;
        }

        // the release version (csproj <Version>, or -p:Version from the release tag), without the +commit suffix
        public static readonly string KitVersion =
            (((System.Reflection.AssemblyInformationalVersionAttribute)System.Attribute.GetCustomAttribute(
                typeof(Program).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute)))?.InformationalVersion ?? "0.0.0").Split('+')[0];

        static async Task RunServer()
        {
            var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { Args = new string[0] });
            builder.Logging.ClearProviders();
            builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);   // stdout is the MCP channel
            builder.Logging.SetMinimumLevel(LogLevel.Warning);
            builder.Services
                .AddMcpServer(o =>
                {
                    o.ServerInfo = new Implementation { Name = "ssis-agent-kit", Version = KitVersion };
                    o.ServerInstructions = Kit.Instructions;
                })
                .WithStdioServerTransport()
                .WithTools<SsisTools>();
            await builder.Build().RunAsync();
        }
    }
}
