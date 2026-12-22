using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace BunonBrain.Api.Tests;

/// <summary>
/// Startup against a busy Supabase pooler: the connection string is tuned so
/// idle connections are given back quickly, and startup waits for a free
/// slot instead of crashing (Render deploy 2026-12-22 crashed in a loop).
/// </summary>
public sealed class DatabaseStartupTests
{
    private const string Pooler =
        "Host=aws-0-ap-south-1.pooler.supabase.com;Port=5432;Database=postgres;Username=postgres.ref;Password=p;Maximum Pool Size=10";

    private static PostgresException MaxClients() =>
        new("(EMAXCONNSESSION) max clients reached in session mode - max clients are limited to pool_size: 15",
            "FATAL", "FATAL", "XX000");

    [Fact]
    public void Supabase_pooler_strings_drop_idle_connections_fast_and_skip_kerberos()
    {
        var tuned = new NpgsqlConnectionStringBuilder(Program.TuneConnectionString(Pooler));

        Assert.Equal(GssEncryptionMode.Disable, tuned.GssEncryptionMode);
        Assert.Equal(30, tuned.ConnectionIdleLifetime);
        Assert.Equal(5, tuned.ConnectionPruningInterval);
        Assert.Equal(2, tuned.MinPoolSize);
        Assert.Equal(30, tuned.KeepAlive);
        Assert.Equal(10, tuned.MaxPoolSize);
        Assert.Equal("p", tuned.Password);
        Assert.True(Program.SameDatabase(Pooler, tuned.ConnectionString));
    }

    [Fact]
    public void Values_the_operator_wrote_are_kept()
    {
        var tuned = new NpgsqlConnectionStringBuilder(Program.TuneConnectionString(
            Pooler + ";Connection Idle Lifetime=120;ConnectionPruningInterval=20;Gss Encryption Mode=Prefer;Minimum Pool Size=0;Keepalive=0"));

        Assert.Equal(120, tuned.ConnectionIdleLifetime);
        Assert.Equal(0, tuned.MinPoolSize);
        Assert.Equal(0, tuned.KeepAlive);
        Assert.Equal(20, tuned.ConnectionPruningInterval);
        Assert.Equal(GssEncryptionMode.Prefer, tuned.GssEncryptionMode);
    }

    [Fact]
    public void Other_hosts_only_lose_the_kerberos_attempt()
    {
        const string local = "Host=localhost;Port=5432;Database=bunonbrain;Username=postgres;Password=postgres";
        var tuned = new NpgsqlConnectionStringBuilder(Program.TuneConnectionString(local));
        var plain = new NpgsqlConnectionStringBuilder(local);

        Assert.Equal(GssEncryptionMode.Disable, tuned.GssEncryptionMode);
        Assert.Equal(plain.ConnectionIdleLifetime, tuned.ConnectionIdleLifetime);
        Assert.Equal(plain.ConnectionPruningInterval, tuned.ConnectionPruningInterval);
        Assert.Equal(plain.MinPoolSize, tuned.MinPoolSize);
    }

    [Fact]
    public void A_string_npgsql_cannot_read_is_left_alone()
    {
        Assert.Equal("this is not a connection string", Program.TuneConnectionString("this is not a connection string"));
    }

    [Fact]
    public void Full_means_too_many_connections_or_the_pooler_limit()
    {
        Assert.True(Program.IsDatabaseFull(MaxClients()));
        Assert.True(Program.IsDatabaseFull(new InvalidOperationException("wrapped", MaxClients())));
        Assert.True(Program.IsDatabaseFull(new PostgresException("sorry, too many clients already", "FATAL", "FATAL", "53300")));
        Assert.False(Program.IsDatabaseFull(new PostgresException("password authentication failed", "FATAL", "FATAL", "28P01")));
        Assert.False(Program.IsDatabaseFull(new TimeoutException()));
        Assert.False(Program.IsDatabaseFull(null));
    }

    [Fact]
    public void Startup_waits_while_the_database_is_full_then_goes_on()
    {
        var tries = 0;
        var slept = new List<TimeSpan>();

        Program.WaitForDatabase(Pooler, NullLogger.Instance, TimeSpan.FromMinutes(10),
            sleep: slept.Add,
            open: _ => { if (++tries < 4) throw MaxClients(); });

        Assert.Equal(4, tries);
        Assert.Equal(new[] { 2.0, 4.0, 8.0 }, slept.Select(s => s.TotalSeconds));
    }

    [Fact]
    public void Startup_gives_up_at_the_limit_with_the_original_error()
    {
        var slept = TimeSpan.Zero;

        var ex = Assert.Throws<PostgresException>(() => Program.WaitForDatabase(
            Pooler, NullLogger.Instance, TimeSpan.FromSeconds(60),
            sleep: d => slept += d,
            open: _ => throw MaxClients()));

        Assert.Equal("XX000", ex.SqlState);
        Assert.InRange(slept.TotalSeconds, 60, 75);
    }

    [Fact]
    public void Other_errors_are_not_waited_on()
    {
        var slept = 0;

        Assert.Throws<PostgresException>(() => Program.WaitForDatabase(
            Pooler, NullLogger.Instance, TimeSpan.FromMinutes(10),
            sleep: _ => slept++,
            open: _ => throw new PostgresException("password authentication failed", "FATAL", "FATAL", "28P01")));

        Assert.Equal(0, slept);
    }
}
