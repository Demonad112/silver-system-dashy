using System.Reflection;
using NetArchTest.Rules;

namespace Board.Platform.Tests;

public sealed class ArchitectureTests
{
    private static readonly string[] ClientTypes =
    [
        "System.Net.Http.HttpClient",
        "System.Net.Http.HttpClientHandler",
        "System.Net.Http.SocketsHttpHandler",
        "System.Net.Http.IHttpClientFactory",
        "System.Net.Sockets.TcpClient",
        "System.Net.WebSockets.ClientWebSocket",
    ];

    private static readonly Assembly[] ProductAssemblies =
    [
        typeof(Board.Core.BoardInfo).Assembly,
        typeof(Board.Store.BoardStore).Assembly,
        typeof(Board.Audit.AuditLog).Assembly,
        typeof(Board.Config.ClientConfigLoader).Assembly,
        typeof(Board.Platform.Egress.EgressGuard).Assembly,
        typeof(Board.App.Program).Assembly,
    ];

    [Fact]
    public void Only_the_egress_namespace_references_http_client_types()
    {
        foreach (var assembly in ProductAssemblies)
        {
            var result = Types.InAssembly(assembly)
                .That().DoNotResideInNamespaceStartingWith("Board.Platform.Egress")
                .ShouldNot().HaveDependencyOnAny(ClientTypes)
                .GetResult();
            Assert.True(result.IsSuccessful, $"{assembly.GetName().Name} bypasses EgressClientFactory: {string.Join(", ", result.FailingTypeNames ?? [])}");
        }
    }

    [Fact]
    public void The_rule_has_teeth_it_flags_a_type_that_builds_its_own_client()
    {
        var result = Types.InAssembly(typeof(ArchitectureTests).Assembly)
            .That().HaveName(nameof(Offender))
            .ShouldNot().HaveDependencyOnAny(ClientTypes)
            .GetResult();
        Assert.False(result.IsSuccessful);
    }

    [Fact]
    public void Source_files_outside_egress_do_not_construct_clients_or_handlers()
    {
        var src = Path.Combine(RepoRoot.Find(), "src");
        var egress = Path.Combine(src, "Board.Platform", "Egress") + Path.DirectorySeparatorChar;
        var offenders = Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => !f.StartsWith(egress, StringComparison.Ordinal))
            .Where(f => ClientTypes.Select(t => t[(t.LastIndexOf('.') + 1)..]).Any(n => File.ReadAllText(f).Contains(n, StringComparison.Ordinal)))
            .Select(f => Path.GetRelativePath(src, f))
            .ToList();
        Assert.Empty(offenders);
    }

    internal static class Offender
    {
        public static (HttpClient, HttpClient) Make() => (new HttpClient(), new HttpClient());
    }
}
