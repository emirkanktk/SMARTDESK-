using SmartDesk.Application.Resources;
using SmartDesk.Domain.Enums;

namespace SmartDesk.Application.Common.Models;

// How a person is named on every screen: "First Last", their email when they gave no name, and
// "Former user", in the reader's language, once their personal data is erased (ADR-0074).
public static class PersonNames
{
    public static string Display(string? firstName, string? lastName, string? email, bool erased) =>
        erased ? Messages.Accounts_FormerUser
        : $"{firstName} {lastName}".Trim() is { Length: > 0 } name ? name : email ?? string.Empty;
}

// One account as the user-management screens see it (ADR-0020).
public sealed record UserAccount(
    Guid Id,
    string FirstName,
    string LastName,
    string Email,
    string Role,
    AccountStatus Status,
    Guid? ManagerId,
    string? ManagerName,
    DateTime CreatedAt,
    int TeamSize,
    bool MustChangePassword = false)
{
    public string DisplayName => PersonNames.Display(FirstName, LastName, Email, ErasedAt is not null);

    // The language emails to them are written in (ADR-0023); null until they first sign in.
    public string? Language { get; init; }

    // When their personal data was erased (ADR-0074): the names and email are empty then, and
    // nothing about the account can change any more.
    public DateTime? ErasedAt { get; init; }
}

public sealed record UserFilter(
    AccountStatus? Status = null,
    string? Role = null,
    Guid? ManagerId = null,
    string? Search = null);

// MustChangePassword: the password was chosen by someone else - an Admin or Manager adding the
// account - so its owner has to replace it at their first sign-in (ADR-0021). Language: what
// their emails are written in until they sign in themselves (ADR-0023).
public sealed record NewAccount(
    string FirstName,
    string LastName,
    string Email,
    string Role,
    AccountStatus Status,
    Guid? ManagerId,
    string Password,
    bool MustChangePassword = false,
    string? Language = null);

public sealed record CreateAccountResult(Guid? Id, IReadOnlyList<string> PasswordErrors)
{
    public bool Succeeded => Id is not null;
}
