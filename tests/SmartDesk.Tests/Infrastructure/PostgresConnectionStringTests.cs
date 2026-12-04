using FluentAssertions;
using Npgsql;
using SmartDesk.Infrastructure.Persistence;

namespace SmartDesk.Tests.Infrastructure;

// A hosted database's URL, as Neon's dashboard gives it, read as Npgsql's keywords (ADR-0068).
public class PostgresConnectionStringTests
{
    [Fact]
    public void A_url_becomes_keywords_with_its_tls_and_channel_binding()
    {
        var normalized = PostgresConnectionString.Normalize(
            "postgresql://neondb_owner:p%40ss%3Aw0rd@ep-quiet-sky-123456.eu-central-1.aws.neon.tech/neondb?sslmode=require&channel_binding=require");

        var builder = new NpgsqlConnectionStringBuilder(normalized);
        builder.Host.Should().Be("ep-quiet-sky-123456.eu-central-1.aws.neon.tech");
        builder.Port.Should().Be(PostgresConnectionString.DefaultPort);
        builder.Database.Should().Be("neondb");
        builder.Username.Should().Be("neondb_owner");
        builder.Password.Should().Be("p@ss:w0rd");
        builder.SslMode.Should().Be(SslMode.Require);
        builder.ChannelBinding.Should().Be(ChannelBinding.Require);
    }

    [Fact]
    public void A_port_and_the_older_scheme_are_kept_and_what_npgsql_has_no_word_for_is_left_out()
    {
        var builder = new NpgsqlConnectionStringBuilder(PostgresConnectionString.Normalize(
            "postgres://app:secret@db.example.com:6543/smartdesk?sslmode=verify-full&application_name=x&options=endpoint%3Dep"));

        builder.Port.Should().Be(6543);
        builder.Database.Should().Be("smartdesk");
        builder.SslMode.Should().Be(SslMode.VerifyFull);
        builder.ApplicationName.Should().BeNull();
    }

    [Theory]
    [InlineData("Host=localhost;Port=5432;Database=smartdesk;Username=smartdesk;Password=x")]
    [InlineData("")]
    [InlineData(null)]
    public void Keywords_or_nothing_stay_as_they_are(string? value) =>
        PostgresConnectionString.Normalize(value).Should().Be(value);
}
