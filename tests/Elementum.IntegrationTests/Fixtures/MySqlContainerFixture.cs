using System.Text.RegularExpressions;
using Testcontainers.MySql;

namespace Elementum.IntegrationTests.Fixtures;

/// <summary>
/// Shared MySQL container for all tests that need a real database. Uses the same image as docker-compose.yml.
/// Its data is only kept in memory. This makes the tests faster, because MySQL does not have to wait for the disk.
/// </summary>
public sealed class MySqlContainerFixture : IAsyncLifetime
{
    public MySqlContainer Container { get; } = new MySqlBuilder(ReadImage())
        .WithDatabase("elementum_test")
        .WithUsername("elementum")
        .WithPassword("elementum_test")
        .WithTmpfsMount("/var/lib/mysql")
        .Build();

    public string ConnectionString => Container.GetConnectionString();

    private static string ReadImage()
    {
        var compose = File.ReadAllText(RepositoryFolder.GetPath("docker", "docker-compose.yml"));
        var image = Regex.Match(compose, @"^\s+image: (mysql:\d+\.\d+\.\d+)\s*$", RegexOptions.Multiline);
        Assert.True(image.Success, "docker-compose.yml must use a fixed MySQL version, e.g. mysql:8.4.13.");
        return image.Groups[1].Value;
    }

    public Task InitializeAsync() => Container.StartAsync();

    public async Task DisposeAsync() => await Container.DisposeAsync();
}
