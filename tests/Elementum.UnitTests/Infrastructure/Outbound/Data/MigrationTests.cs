using Elementum.Infrastructure.Outbound.Data;
using Microsoft.EntityFrameworkCore;

namespace Elementum.UnitTests.Infrastructure.Outbound.Data;

public class MigrationTests
{
    // RIGHT-BI[C]EP: Every change of the model needs a migration. Otherwise, the tables do not match the code
    [Fact]
    public void Model_HasNoPendingChanges()
    {
        // Arrange - only compares the model with the migrations, so no database is needed
        var options = new DbContextOptionsBuilder<ElementumDbContext>()
            .UseMySql("Server=127.0.0.1;", new MySqlServerVersion(new Version(8, 0, 36)))
            .Options;
        using var db = new ElementumDbContext(options);

        // Act & Assert
        Assert.False(db.Database.HasPendingModelChanges());
    }
}
