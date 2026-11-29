using Elementum.Domain.Entities;
using Elementum.Infrastructure.Outbound.Data.Entities;
using Microsoft.EntityFrameworkCore;

namespace Elementum.Infrastructure.Outbound.Data;

/// <summary>
/// Entity Framework Core DbContext for Elementum.
/// Provides relational schema mapping and DbSets for MySQL database tables, and sets the audit timestamps on save.
/// </summary>
public class ElementumDbContext(DbContextOptions<ElementumDbContext> options, TimeProvider? timeProvider = null)
    : DbContext(options)
{
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    /// <summary>DbSet for the <c>metals</c> table.</summary>
    public DbSet<Metals> Metals => Set<Metals>();

    /// <summary>DbSet for the <c>price_history</c> table.</summary>
    public DbSet<PriceHistory> PriceHistory => Set<PriceHistory>();

    /// <summary>DbSet for the <c>distributed_locks</c> table.</summary>
    public DbSet<DistributedLockEntity> DistributedLocks => Set<DistributedLockEntity>();

    /// <summary>DbSet for the <c>daily_price_summaries</c> table (one candle per metal, currency and UTC day).</summary>
    public DbSet<DailyPriceSummary> DailyPriceSummaries => Set<DailyPriceSummary>();

    /// <inheritdoc />
    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        SetAuditTimestamps();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    /// <inheritdoc />
    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        SetAuditTimestamps();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>
    /// <see cref="DailyPriceSummary.UpdatedAtUtc"/> is also the concurrency token. It only changes together with the
    /// candle, so saving an unchanged candle does not conflict with other processes.
    /// </summary>
    private void SetAuditTimestamps()
    {
        var now = _timeProvider.GetUtcNow().UtcDateTime;
        foreach (var entry in ChangeTracker.Entries<DailyPriceSummary>())
        {
            if (entry.State == EntityState.Added)
                entry.Property(x => x.CreatedAtUtc).CurrentValue = now;
            if (entry.State is EntityState.Added or EntityState.Modified)
                entry.Property(x => x.UpdatedAtUtc).CurrentValue = now;
        }
    }

    /// <summary>
    /// Configures global decimal precision (18, 4) for all currency and spot price properties across the entire domain model.
    /// </summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<decimal>().HavePrecision(18, 4);
    }

    /// <summary>Configures the entity model: table names, keys, precision, and column mappings.</summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Metals>(e =>
        {
            e.ToTable("metals");
            e.HasKey(x => x.Id);
            e.Property(x => x.Symbol).HasColumnName("symbol").HasMaxLength(8).IsRequired();
            e.HasIndex(x => x.Symbol).IsUnique().HasDatabaseName("IX_metals_symbol");
            e.Property(x => x.CreatedAt).HasColumnName("created_at");
        });

        modelBuilder.Entity<PriceHistory>(e =>
        {
            e.ToTable("price_history");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.MetalId, x.Currency, x.ReferenceTimestamp })
                .IsUnique()
                .HasDatabaseName("IX_price_history_metal_id_currency_reference_timestamp");
            e.HasIndex(x => new { x.MetalId, x.Currency, x.EntryDate })
                .HasDatabaseName("IX_price_history_metal_id_currency_entry_date");
            e.HasIndex(x => x.EntryDate).HasDatabaseName("IX_price_history_entry_date");
            e.HasOne(x => x.Metal).WithMany(m => m.PriceHistory).HasForeignKey(x => x.MetalId).OnDelete(DeleteBehavior.Cascade);

            e.Property(x => x.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
            e.Property(x => x.MetalId).HasColumnName("metal_id");
            e.Property(x => x.ReferenceTimestamp).HasColumnName("reference_timestamp").HasColumnType("bigint");
            e.Property(x => x.EntryDate).HasColumnName("entry_date");
            e.Property(x => x.Price).HasColumnName("price");
            e.Property(x => x.PrevClosePrice).HasColumnName("prev_close_price");
            e.Property(x => x.OpenPrice).HasColumnName("open_price");
            e.Property(x => x.LowPrice).HasColumnName("low_price");
            e.Property(x => x.HighPrice).HasColumnName("high_price");
            e.Property(x => x.Ch).HasColumnName("ch");
            e.Property(x => x.Chp).HasColumnName("chp");
        });

        modelBuilder.Entity<DistributedLockEntity>(e =>
        {
            e.ToTable("distributed_locks");
            e.HasKey(x => x.Resource);
            e.Property(x => x.Resource).HasColumnName("resource").HasMaxLength(128).IsRequired();
            e.Property(x => x.AcquiredBy).HasColumnName("acquired_by").HasMaxLength(128).IsRequired();
            e.Property(x => x.AcquiredAtUtc).HasColumnName("acquired_at_utc").IsRequired();
            e.Property(x => x.ExpiresAtUtc).HasColumnName("expires_at_utc").IsConcurrencyToken().IsRequired();
        });

        modelBuilder.Entity<DailyPriceSummary>(e =>
        {
            e.ToTable("daily_price_summaries");
            e.HasKey(x => x.Id);
            e.HasIndex(x => new { x.MetalId, x.Currency, x.EntryDate }).IsUnique();
            e.HasIndex(x => x.EntryDate).HasDatabaseName("IX_daily_price_summaries_entry_date");
            e.HasOne(x => x.Metal).WithMany(m => m.DailySummaries).HasForeignKey(x => x.MetalId).OnDelete(DeleteBehavior.Cascade);

            e.Property(x => x.MetalId).HasColumnName("metal_id").IsRequired();
            e.Property(x => x.Currency).HasColumnName("currency").HasMaxLength(3).IsRequired();
            e.Property(x => x.EntryDate).HasColumnName("entry_date").IsRequired();
            e.Property(x => x.OpenPrice).HasColumnName("open_price").IsRequired();
            e.Property(x => x.HighPrice).HasColumnName("high_price").IsRequired();
            e.Property(x => x.LowPrice).HasColumnName("low_price").IsRequired();
            e.Property(x => x.ClosePrice).HasColumnName("close_price").IsRequired();
            e.Property(x => x.ExchangeRateEurUsd).HasColumnName("exchange_rate_eur_usd").HasPrecision(18, 8);
            e.Property(x => x.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
            e.Property(x => x.UpdatedAtUtc).HasColumnName("updated_at_utc").IsConcurrencyToken().IsRequired();
        });
    }
}
