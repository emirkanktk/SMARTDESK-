using FluentAssertions;
using Microsoft.Extensions.Hosting.Internal;
using SmartDesk.Infrastructure.Identity;

namespace SmartDesk.Tests.Infrastructure;

// The demo people's passwords (ADR-0068): the README's in Development; anywhere else - a demo
// office seeded on purpose, such as the free cloud one - one of their own that nobody is told.
public class DemoAccountPasswordTests
{
    [Fact]
    public void Development_keeps_the_readme_password_and_anywhere_else_each_account_gets_its_own()
    {
        var production = new HostingEnvironment { EnvironmentName = "Production" };

        IdentityDataSeeder.DemoPasswordIn(new HostingEnvironment { EnvironmentName = "Development" })
            .Should().Be(IdentityDataSeeder.DemoPassword);
        var first = IdentityDataSeeder.DemoPasswordIn(production);
        var second = IdentityDataSeeder.DemoPasswordIn(production);

        first.Should().NotBe(IdentityDataSeeder.DemoPassword).And.NotBe(second);
        // What Identity asks of a password by default: a digit, both cases, a symbol, length.
        first.Should().MatchRegex("[0-9]").And.MatchRegex("[a-z]").And.MatchRegex("[A-Z]").And.MatchRegex("[^a-zA-Z0-9]");
        first.Length.Should().BeGreaterThanOrEqualTo(24);
    }
}
