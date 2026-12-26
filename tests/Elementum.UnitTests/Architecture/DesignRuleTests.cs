using Elementum.Api.Inbound.Controllers;
using Elementum.Application.Inbound.UseCases.Ingestion;
using Elementum.Application.Ports.Outbound;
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
    public void RuleWithoutTypes_Fails()
    {
        // Negative lock: a rule that checks nothing must not pass
        var types = Types.InAssembly(typeof(LivePricesController).Assembly).That().ResideInNamespace("Elementum.Api.Renamed");

        Assert.ThrowsAny<Xunit.Sdk.XunitException>(
            () => ArchitectureAssert.Rule("Classes must be public", types, t => t.Should().BePublic()));
    }

    [Fact]
    public void ApiControllers_Should_InheritFromControllerBase() =>
        ArchitectureAssert.Rule(
            "API controllers must inherit from ControllerBase",
            Types.InAssembly(typeof(LivePricesController).Assembly)
                .That().ResideInNamespace("Elementum.Api.Inbound.Controllers").And().AreClasses(),
            types => types.Should().Inherit(typeof(ControllerBase)));

    [Fact]
    public void DomainEntities_Should_BePublicClasses() =>
        ArchitectureAssert.Rule(
            "Domain entities must be public classes",
            Types.InAssembly(typeof(Elementum.Domain.Entities.Metal).Assembly)
                .That().ResideInNamespace("Elementum.Domain.Entities"),
            types => types.Should().BePublic().And().BeClasses());

    [Fact]
    public void DomainPorts_Should_BePublicInterfaces() =>
        ArchitectureAssert.Rule(
            "Domain ports must be public interfaces",
            Types.InAssembly(typeof(IPriceHistoryRepository).Assembly)
                .That().ResideInNamespaceStartingWith("Elementum.Domain.Ports"),
            types => types.Should().BePublic().And().BeInterfaces());

    [Fact]
    public void DomainExceptions_Should_InheritFromDomainException()
    {
        var exceptions = typeof(DomainException).Assembly.GetTypes()
            .Where(type => type.IsSubclassOf(typeof(Exception)) && type != typeof(DomainException))
            .ToList();

        Assert.NotEmpty(exceptions);
        Assert.All(exceptions, type => Assert.True(
            type.IsSubclassOf(typeof(DomainException)),
            $"{type.Name} must inherit from DomainException, so all broken rules of the domain have the same base class."));
    }

    [Fact]
    public void IDistributedLock_Should_BeAsyncDisposableOnly()
    {
        // Releasing the lock needs the database, so it must not block a thread
        Assert.True(typeof(IAsyncDisposable).IsAssignableFrom(typeof(IDistributedLock)));
        Assert.False(typeof(IDisposable).IsAssignableFrom(typeof(IDistributedLock)));
    }

    [Theory]
    [InlineData(typeof(Elementum.Domain.Entities.Metal))]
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
