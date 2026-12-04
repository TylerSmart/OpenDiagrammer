using ModelContextProtocol.Protocol;

namespace App.API.Mcp;

public static class McpServiceCollectionExtensions
{
    public static IServiceCollection AddAppMcpServer(
        this IServiceCollection services,
        IConfiguration configuration
    )
    {
        var appName = configuration["App:Name"] ?? "OpenDiagrammer";
        services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new Implementation
                {
                    Name = $"{appName} MCP Server",
                    Version = "1.0.0",
                };
            })
            .WithHttpTransport(options =>
            {
                options.Stateless = true;
            })
            .WithTools<BoardMcpTools>();

        return services;
    }
}
