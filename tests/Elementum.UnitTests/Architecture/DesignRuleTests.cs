using Elementum.Api.Inbound.Controllers;
using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Application.Inbound.UseCases.Prices;
using Elementum.Domain.Exceptions;
using Elementum.Domain.Ports.Outbound;
using Elementum.Infrastructure.Outbound.Caching;
using Elementum.UnitTests.Architecture.Probes;
using Microsoft.AspNetCore.Mvc;
using NetArchTest.Rules;

namespace Elementum.UnitTests.Architecture;

/// <summary>
/// Verifies object-oriented design and encapsulation rules.
/// NetArchTest structural rules — not categorized under RIGHT-BICEP behavioral tests.
/// </summary>
public class DesignRuleTests
{
    [Fact]
    public void ApiControllers_Should_InheritFromControllerBase()
    {
        var result = Types.InAssembly(typeof(LivePricesController).Assembly)
            .That()
            .ResideInNamespace("Elementum.Api.Inbound.Controllers")
            .And()
            .AreClasses()
            .Should()
            .Inherit(typeof(ControllerBase))
            .GetResult();

        Assert.True(result.IsSuccessful, $"API controllers must inherit from ControllerBase: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void DomainEntities_Should_BePublicClasses()
    {
        var result = Types.InAssembly(typeof(Elementum.Domain.Entities.Metals).Assembly)
            .That()
            .ResideInNamespace("Elementum.Domain.Entities")
            .Should()
            .BePublic()
            .And()
            .BeClasses()
            .GetResult();

        Assert.True(result.IsSuccessful, $"Domain entities must be public classes: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void DomainPorts_Should_BePublicInterfaces()
    {
        var result = Types.InAssembly(typeof(Elementum.Domain.Ports.Outbound.IPriceHistoryRepository).Assembly)
            .That()
            .ResideInNamespaceStartingWith("Elementum.Domain.Ports")
            .Should()
            .BePublic()
            .And()
            .BeInterfaces()
            .GetResult();

        Assert.True(result.IsSuccessful, $"Domain ports must be public interfaces: {string.Join(", ", result.FailingTypeNames ?? Array.Empty<string>())}");
    }

    [Fact]
    public void DomainExceptions_Should_InheritFromDomainException()
    {
        var exceptions = typeof(DomainException).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(Exception)) && type != typeof(DomainException))
            .ToList();

        Assert.NotEmpty(exceptions);
        Assert.All(exceptions, type => Assert.True(
            type.IsSubclassOf(typeof(DomainException)),
            $"{type.Name} must inherit from DomainException. Otherwise the API does not treat it as a client error."));
    }

    [Fact]
    public void IngestPricesUseCase_Should_Implement_IIngestPricesUseCase()
    {
        var result = Types.InAssembly(typeof(IngestPricesUseCase).Assembly)
            .That()
            .HaveName("IngestPricesUseCase")
            .Should()
            .ImplementInterface(typeof(IIngestPricesUseCase))
            .GetResult();

        Assert.True(result.IsSuccessful, "IngestPricesUseCase must implement IIngestPricesUseCase");
    }

    [Fact]
    public void GetPriceHistoryUseCase_Should_Implement_IGetPriceHistoryUseCase()
    {
        var result = Types.InAssembly(typeof(GetPriceHistoryUseCase).Assembly)
            .That()
            .HaveName("GetPriceHistoryUseCase")
            .Should()
            .ImplementInterface(typeof(IGetPriceHistoryUseCase))
            .GetResult();

        Assert.True(result.IsSuccessful, "GetPriceHistoryUseCase must implement IGetPriceHistoryUseCase");
    }

    [Fact]
    public void CachedGetPriceHistoryUseCase_Should_Implement_IGetPriceHistoryUseCase()
    {
        var result = Types.InAssembly(typeof(CachedGetPriceHistoryUseCase).Assembly)
            .That()
            .HaveName("CachedGetPriceHistoryUseCase")
            .Should()
            .ImplementInterface(typeof(IGetPriceHistoryUseCase))
            .GetResult();

        Assert.True(result.IsSuccessful, "CachedGetPriceHistoryUseCase must implement IGetPriceHistoryUseCase");
    }

    [Fact]
    public void IDistributedLock_Should_BeAsyncDisposableOnly()
    {
        var result = Types.InAssembly(typeof(IDistributedLock).Assembly)
            .That()
            .HaveName("IDistributedLock")
            .ShouldNot()
            .ImplementInterface(typeof(IDisposable))
            .GetResult();

        Assert.True(result.IsSuccessful, "IDistributedLock must not implement IDisposable; release only via DisposeAsync");
    }

    [Theory]
    [InlineData(typeof(Elementum.Domain.Entities.Metals))]
    [InlineData(typeof(IngestPricesUseCase))]
    [InlineData(typeof(CachedGetPriceHistoryUseCase))]
    [InlineData(typeof(LivePricesController))]
    [InlineData(typeof(Elementum.Worker.Worker))]
    [InlineData(typeof(Elementum.Cli.Program))]
    public void Assembly_ShouldNot_AccessSystemClockDirectly(Type typeInAssembly)
    {
        var violations = ClockAccessRules.DirectClockAccesses(typeInAssembly.Assembly);

        Assert.True(violations.Count == 0, $"Use TimeProvider instead of the system clock: {string.Join(", ", violations)}");
    }

    [Fact]
    public void ClockAccessProbe_IsReported()
    {
        var violations = ClockAccessRules.DirectClockAccesses(typeof(ClockAccessProbe).Assembly)
            .Where(name => name.Contains(nameof(ClockAccessProbe), StringComparison.Ordinal))
            .ToList();

        Assert.Equal(3, violations.Count);
        Assert.Contains(violations, name => name.Contains("::ReadClock(", StringComparison.Ordinal));
        Assert.Contains(violations, name => name.Contains("<ReadClockAsync>", StringComparison.Ordinal));
        Assert.Contains(violations, name => name.Contains("::WaitWithoutTimeProvider(", StringComparison.Ordinal));
    }
}
