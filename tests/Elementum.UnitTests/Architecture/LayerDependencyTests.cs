using Elementum.Api.Inbound.Controllers;
using NetArchTest.Rules;

namespace Elementum.UnitTests.Architecture;

/// <summary>
/// Enforces hexagonal architecture dependency boundaries across all solution layers.
/// NetArchTest structural rules — not categorized under RIGHT-BICEP behavioral tests.
/// </summary>
public class LayerDependencyTests
{
    private const string ContractsNamespace = "Elementum.Contracts";
    private const string DomainNamespace = "Elementum.Domain";
    private const string ApplicationNamespace = "Elementum.Application";
    private const string InfrastructureNamespace = "Elementum.Infrastructure";
    private const string ApiNamespace = "Elementum.Api";
    private const string WorkerNamespace = "Elementum.Worker";
    private const string CliNamespace = "Elementum.Cli";

    [Fact]
    public void Domain_ShouldNot_HaveDependencyOn_OtherProjects()
    {
        // Domain is the pure core and must never reference any outer layer
        var result = Types.InAssembly(typeof(Elementum.Domain.Entities.Metal).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                ContractsNamespace,
                ApplicationNamespace,
                InfrastructureNamespace,
                ApiNamespace,
                WorkerNamespace,
                CliNamespace)
            .GetResult();

        Assert.True(result.IsSuccessful, $"Domain layer has illegal outer dependencies: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void Domain_ShouldNot_HaveDependencyOn_EntityFrameworkCore()
    {
        // Domain core must stay pure and free from ORM frameworks
        var result = Types.InAssembly(typeof(Elementum.Domain.Entities.Metal).Assembly)
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();

        Assert.True(result.IsSuccessful, "Domain layer must not depend on Microsoft.EntityFrameworkCore");
    }

    [Fact]
    public void DomainPorts_ShouldNot_ExposeIQueryable()
    {
        // IQueryable on a Domain port leaks LINQ/EF composition into Application.
        var queryableMethods = typeof(Elementum.Domain.Ports.Outbound.IPriceHistoryReadRepository).Assembly
            .GetTypes()
            .Where(t => t.IsInterface && t.Namespace is not null && t.Namespace.StartsWith("Elementum.Domain.Ports", StringComparison.Ordinal))
            .SelectMany(QueryableBoundaryRules.DeferredQueryMethods)
            .ToList();

        Assert.True(
            queryableMethods.Count == 0,
            $"Domain ports must not return IQueryable: {string.Join(", ", queryableMethods)}");
    }

    [Fact]
    public void ResilienceDecoratorAndPorts_ShouldNot_PassThroughIQueryable()
    {
        // Query* passthrough on the decorator would execute EF outside Polly retry.
        var leaks = QueryableBoundaryRules.ProductionDeferredQueryMethods();

        Assert.True(
            leaks.Count == 0,
            $"Ports and ResilientPriceHistoryRepository must return materialized collections, not IQueryable: {string.Join(", ", leaks)}");
    }

    [Fact]
    public void QueryablePassthroughProbe_IsReportedAsDeferredQuery()
    {
        // Negative lock: the helper must fail open IQueryable methods, not only empty production types.
        var leaks = QueryableBoundaryRules.DeferredQueryMethods(typeof(Probes.QueryablePassthroughProbe));

        Assert.Contains("QueryablePassthroughProbe.QueryPriceHistoryAll", leaks);
    }

    [Fact]
    public void Contracts_ShouldNot_HaveDependencyOn_OtherProjects()
    {
        // The contracts of the REST API are shared with clients, so they must not bring anything else with them
        var result = Types.InAssembly(typeof(Elementum.Contracts.MetalDto).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                DomainNamespace,
                ApplicationNamespace,
                InfrastructureNamespace,
                ApiNamespace,
                WorkerNamespace,
                CliNamespace)
            .GetResult();

        Assert.True(result.IsSuccessful, $"Contracts have illegal dependencies: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void Cli_Should_OnlyDependOn_Contracts()
    {
        // The CLI is a client of the REST API. It must not use the code of the server
        var references = typeof(Elementum.Cli.Program).Assembly.GetReferencedAssemblies()
            .Select(assembly => assembly.Name!)
            .Where(name => name.StartsWith("Elementum.", StringComparison.Ordinal));

        Assert.Equal([ContractsNamespace], references);
    }

    [Fact]
    public void Application_ShouldNot_HaveDependencyOn_InfrastructureOrPresentation()
    {
        // Application layer only depends on Domain, never on Infrastructure or Presentation (Api/Worker/Cli)
        var result = Types.InAssembly(typeof(Elementum.Application.Inbound.UseCases.Prices.LivePricesUseCase).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                InfrastructureNamespace,
                ApiNamespace,
                WorkerNamespace,
                CliNamespace)
            .GetResult();

        Assert.True(result.IsSuccessful, $"Application layer has illegal outer dependencies: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void Application_ShouldNot_HaveDependencyOn_EntityFrameworkCore()
    {
        // Application layer operates on Domain abstractions/Ports, not EF Core directly
        var result = Types.InAssembly(typeof(Elementum.Application.Inbound.UseCases.Prices.LivePricesUseCase).Assembly)
            .ShouldNot()
            .HaveDependencyOn("Microsoft.EntityFrameworkCore")
            .GetResult();

        Assert.True(result.IsSuccessful, "Application layer must not depend on Microsoft.EntityFrameworkCore");
    }

    [Fact]
    public void Infrastructure_ShouldNot_HaveDependencyOn_PresentationLayers()
    {
        // Infrastructure implements Driven Ports for Domain/Application and must not depend on Api, Worker, or Cli
        var result = Types.InAssembly(typeof(Elementum.Infrastructure.Outbound.Data.ElementumDbContext).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                ApiNamespace,
                WorkerNamespace,
                CliNamespace)
            .GetResult();

        Assert.True(result.IsSuccessful, $"Infrastructure layer has illegal dependencies on Presentation: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void ApiControllers_ShouldNot_HaveDirectDependencyOn_DbContext()
    {
        // Controllers in Elementum.Api must consume Application Use Cases, not DbContext directly
        var result = Types.InAssembly(typeof(LivePricesController).Assembly)
            .That()
            .ResideInNamespace("Elementum.Api.Inbound.Controllers")
            .ShouldNot()
            .HaveDependencyOn("Elementum.Infrastructure.Outbound.Data.ElementumDbContext")
            .GetResult();

        Assert.True(result.IsSuccessful, "API Controllers must not depend directly on ElementumDbContext (use Application Use Cases instead)");
    }

    [Fact]
    public void WorkerJobs_ShouldNot_HaveDirectDependencyOn_DbContext()
    {
        // Jobs in Elementum.Worker must consume Application Use Cases, not DbContext directly
        var result = Types.InAssembly(typeof(Elementum.Worker.Inbound.Jobs.MetalsIngestionJob).Assembly)
            .That()
            .ResideInNamespace("Elementum.Worker.Inbound.Jobs")
            .ShouldNot()
            .HaveDependencyOn("Elementum.Infrastructure.Outbound.Data.ElementumDbContext")
            .GetResult();

        Assert.True(result.IsSuccessful, "Worker Jobs must not depend directly on ElementumDbContext (use Application Use Cases instead)");
    }

    [Fact]
    public void PresentationLayers_ShouldNot_DependOn_EachOther()
    {
        // Api and Worker are independent driving adapters and must never reference each other
        var apiResult = Types.InAssembly(typeof(LivePricesController).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny(WorkerNamespace, CliNamespace)
            .GetResult();

        Assert.True(apiResult.IsSuccessful, "API project must not depend on Worker or Cli");

        var workerResult = Types.InAssembly(typeof(Elementum.Worker.Inbound.Jobs.MetalsIngestionJob).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny(ApiNamespace, CliNamespace)
            .GetResult();

        Assert.True(workerResult.IsSuccessful, "Worker project must not depend on Api or Cli");
    }
}
