using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SmartDesk.Application.Common.Exceptions;
using SmartDesk.Application.Common.Interfaces;
using SmartDesk.Application.Common.Models;
using SmartDesk.Application.Resources;
using SmartDesk.Domain.Constants;
using SmartDesk.Domain.Enums;
using SmartDesk.Infrastructure.Persistence;

namespace SmartDesk.Infrastructure.Identity;

public sealed class UserAccounts(
    UserManager<ApplicationUser> userManager,
    SmartDeskDbContext db,
    UserAccessCache accessCache) : IUserAccounts
{
    public async Task<UserAccount?> FindAsync(Guid id, CancellationToken cancellationToken) =>
        (await ProjectAsync(db.Users.Where(u => u.Id == id), cancellationToken)).SingleOrDefault();

    public async Task<UserAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken)
    {
        var normalized = userManager.NormalizeEmail(email);
        return (await ProjectAsync(db.Users.Where(u => u.NormalizedEmail == normalized), cancellationToken)).SingleOrDefault();
    }

    public async Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken) =>
        await userManager.FindByEmailAsync(email) is not null;

    public async Task<IReadOnlyList<UserAccount>> ListAsync(UserFilter filter, CancellationToken cancellationToken)
    {
        var users = db.Users.AsQueryable();
        if (filter.Status is { } status)
        {
            users = users.Where(u => u.Status == status);
        }

        if (filter.ManagerId is { } managerId)
        {
            users = users.Where(u => u.ManagerId == managerId);
        }

        if (filter.Role is { } role)
        {
            users = users.Where(u => InRole(role).Contains(u.Id));
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim().ToUpperInvariant();
            // Not by an erased account's placeholder address (ADR-0074).
            users = users.Where(u => u.ErasedAt == null
                && (u.NormalizedEmail!.Contains(term) || (u.FirstName + " " + u.LastName).ToUpper().Contains(term)));
        }

        var accounts = await ProjectAsync(users, cancellationToken);

        // An account is listed under its highest role only (see ProjectAsync).
        return filter.Role is null ? accounts : accounts.Where(a => a.Role == filter.Role).ToList();
    }

    public Task<int> CountAsync(string role, AccountStatus status, CancellationToken cancellationToken) =>
        db.Users.CountAsync(u => u.Status == status && InRole(role).Contains(u.Id), cancellationToken);

    public async Task<CreateAccountResult> CreateAsync(NewAccount account, CancellationToken cancellationToken)
    {
        var user = new ApplicationUser
        {
            UserName = account.Email,
            Email = account.Email,
            FirstName = account.FirstName,
            LastName = account.LastName,
            Status = account.Status,
            ManagerId = account.ManagerId,
            CreatedAt = DateTime.UtcNow,
            MustChangePassword = account.MustChangePassword,
            Language = account.Language,
        };

        var result = await userManager.CreateAsync(user, account.Password);
        if (!result.Succeeded)
        {
            // Checked by the handlers first; this is two requests racing for the same email.
            if (result.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateEmail) or nameof(IdentityErrorDescriber.DuplicateUserName)))
            {
                throw new ConflictException(Messages.Accounts_EmailTaken);
            }

            var passwordErrors = result.Errors.Where(e => e.Code.StartsWith("Password", StringComparison.Ordinal)).ToList();
            if (passwordErrors.Count == result.Errors.Count())
            {
                return new CreateAccountResult(null, passwordErrors.Select(e => e.Description).ToList());
            }

            throw new InvalidOperationException(
                "Could not create the account: " + string.Join("; ", result.Errors.Select(e => e.Description)));
        }

        IdentityDataSeeder.EnsureSucceeded(await userManager.AddToRoleAsync(user, account.Role), $"add '{account.Email}' to '{account.Role}'");
        return new CreateAccountResult(user.Id, []);
    }

    public async Task SetStatusAsync(Guid id, AccountStatus status, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(id);
        user.Status = status;
        IdentityDataSeeder.EnsureSucceeded(await userManager.UpdateAsync(user), $"change the status of '{user.Email}'");
        Forget(id);
    }

    public async Task SetRoleAsync(Guid id, string role, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(id);
        var current = await userManager.GetRolesAsync(user);
        IdentityDataSeeder.EnsureSucceeded(await userManager.RemoveFromRolesAsync(user, current), $"clear the roles of '{user.Email}'");
        IdentityDataSeeder.EnsureSucceeded(await userManager.AddToRoleAsync(user, role), $"make '{user.Email}' {role}");
        Forget(id);
    }

    public async Task SetManagerAsync(Guid id, Guid? managerId, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(id);
        user.ManagerId = managerId;
        IdentityDataSeeder.EnsureSucceeded(await userManager.UpdateAsync(user), $"change the team of '{user.Email}'");

        // Their team decides which resources they can use (ADR-0022).
        Forget(id);
    }

    public async Task<IReadOnlyList<string>> SetTemporaryPasswordAsync(Guid id, string password, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(id);

        // Through a reset token rather than remove-then-add: Identity checks the password first,
        // so a refused one leaves the old password in place, and the stamp moves on success.
        var token = await userManager.GeneratePasswordResetTokenAsync(user);
        var result = await userManager.ResetPasswordAsync(user, token, password);
        if (!result.Succeeded)
        {
            return result.Errors.Select(e => e.Description).ToList();
        }

        user.MustChangePassword = true;
        IdentityDataSeeder.EnsureSucceeded(await userManager.UpdateAsync(user), $"require a password change for '{user.Email}'");
        await userManager.ResetAccessFailedCountAsync(user);
        await userManager.SetLockoutEndDateAsync(user, null);
        Forget(id);
        return [];
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        var user = await RequireAsync(id);
        IdentityDataSeeder.EnsureSucceeded(await userManager.DeleteAsync(user), $"delete '{user.Email}'");
        Forget(id);
    }

    public async Task<bool> EraseAsync(Guid id, DateTime erasedAt, CancellationToken cancellationToken)
    {
        // An address that can't receive mail (RFC 2606), unique like the one it replaces, so
        // Identity's indexes hold and nothing is ever sent to a former employee's old inbox.
        var address = $"{id:N}@erased.invalid";
        var normalized = userManager.NormalizeEmail(address);

        // Straight to the columns, so the history never sees the name and email go: they would
        // stay in it as the values before (ADR-0052). A new stamp ends whatever was still signed
        // in, and a new concurrency stamp fails an Admin's change racing this one.
        var erased = await db.Users
            .Where(u => u.Id == id && u.Status == AccountStatus.Disabled && u.ErasedAt == null)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(u => u.FirstName, string.Empty)
                    .SetProperty(u => u.LastName, string.Empty)
                    .SetProperty(u => u.Email, address)
                    .SetProperty(u => u.NormalizedEmail, normalized)
                    .SetProperty(u => u.UserName, address)
                    .SetProperty(u => u.NormalizedUserName, normalized)
                    .SetProperty(u => u.EmailConfirmed, false)
                    .SetProperty(u => u.PasswordHash, (string?)null)
                    .SetProperty(u => u.PhoneNumber, (string?)null)
                    .SetProperty(u => u.PhoneNumberConfirmed, false)
                    .SetProperty(u => u.TwoFactorEnabled, false)
                    .SetProperty(u => u.LockoutEnd, (DateTimeOffset?)null)
                    .SetProperty(u => u.AccessFailedCount, 0)
                    .SetProperty(u => u.MustChangePassword, false)
                    .SetProperty(u => u.Language, (string?)null)
                    .SetProperty(u => u.SecurityStamp, Guid.NewGuid().ToString("N"))
                    .SetProperty(u => u.ConcurrencyStamp, Guid.NewGuid().ToString()),
                cancellationToken);
        if (erased == 0)
        {
            return false;
        }

        // Read after the update, so the save that writes these has nothing else to say.
        var user = await db.Users.SingleAsync(u => u.Id == id, cancellationToken);
        user.ErasedAt = erasedAt;
        user.ManagerId = null;

        await db.UserSessions.Where(s => s.UserId == id).ExecuteDeleteAsync(cancellationToken);
        await db.KnownDevices.Where(d => d.UserId == id).ExecuteDeleteAsync(cancellationToken);

        // Passkeys are Identity's from its schema version 3 on (ADR-0057), which the app always
        // asks for; a context made without the app's options has no such table.
        if (db.Model.FindEntityType(typeof(IdentityUserPasskey<Guid>)) is not null)
        {
            await db.UserPasskeys.Where(p => p.UserId == id).ExecuteDeleteAsync(cancellationToken);
        }

        await db.UserLogins.Where(l => l.UserId == id).ExecuteDeleteAsync(cancellationToken);
        await db.UserTokens.Where(t => t.UserId == id).ExecuteDeleteAsync(cancellationToken);
        await db.UserClaims.Where(c => c.UserId == id).ExecuteDeleteAsync(cancellationToken);
        Forget(id);
        return true;
    }

    public async Task<IReadOnlyList<string>> CheckPasswordRulesAsync(string password)
    {
        var errors = new List<string>();
        foreach (var validator in userManager.PasswordValidators)
        {
            var result = await validator.ValidateAsync(userManager, new ApplicationUser(), password);
            errors.AddRange(result.Errors.Select(e => e.Description));
        }

        return errors;
    }

    public void HashDecoyPassword(string password) =>
        userManager.PasswordHasher.HashPassword(new ApplicationUser(), password);

    private async Task<ApplicationUser> RequireAsync(Guid id) =>
        await userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException("Account", id);

    private void Forget(Guid id) => accessCache.Forget(id);

    private IQueryable<Guid> InRole(string role) =>
        from userRole in db.UserRoles
        join r in db.Roles on userRole.RoleId equals r.Id
        where r.Name == role
        select userRole.UserId;

    private async Task<List<UserAccount>> ProjectAsync(IQueryable<ApplicationUser> users, CancellationToken cancellationToken)
    {
        var rows = await users
            .AsNoTracking()
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email, u.Status, u.ManagerId, u.CreatedAt, u.MustChangePassword, u.Language, u.ErasedAt })
            .ToListAsync(cancellationToken);
        var ids = rows.Select(r => r.Id).ToList();

        var roles = (await (
                from userRole in db.UserRoles
                join role in db.Roles on userRole.RoleId equals role.Id
                where ids.Contains(userRole.UserId)
                select new { userRole.UserId, role.Name })
            .ToListAsync(cancellationToken))
            .ToLookup(r => r.UserId, r => r.Name);

        var managerIds = rows.Where(r => r.ManagerId is not null).Select(r => r.ManagerId!.Value).Distinct().ToList();
        var managers = await db.Users
            .AsNoTracking()
            .Where(u => managerIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FirstName, u.LastName, u.Email, u.ErasedAt })
            .ToDictionaryAsync(u => u.Id, cancellationToken);

        var teamSizes = await db.Users
            .AsNoTracking()
            .Where(u => u.ManagerId != null && ids.Contains(u.ManagerId.Value))
            .GroupBy(u => u.ManagerId!.Value)
            .Select(g => new { ManagerId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.ManagerId, g => g.Count, cancellationToken);

        // Accounts have one role, but one could hold more (e.g. an existing Employee made Admin
        // by BootstrapAdmin). It counts as the highest: Admin, then Manager, then Employee.
        // An erased account's placeholder address is nobody's (ADR-0074): it's shown as none.
        return rows.Select(r => new UserAccount(
                r.Id,
                r.FirstName,
                r.LastName,
                r.ErasedAt is null ? r.Email ?? string.Empty : string.Empty,
                Roles.All.FirstOrDefault(role => roles[r.Id].Contains(role)) ?? Roles.Employee,
                r.Status,
                r.ManagerId,
                r.ManagerId is { } m && managers.TryGetValue(m, out var manager)
                    ? PersonNames.Display(manager.FirstName, manager.LastName, manager.Email, manager.ErasedAt is not null)
                    : null,
                r.CreatedAt,
                teamSizes.GetValueOrDefault(r.Id),
                r.MustChangePassword)
            {
                Language = r.Language,
                ErasedAt = r.ErasedAt,
            })
            .ToList();
    }
}
