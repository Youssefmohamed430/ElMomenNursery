using ElMomenNursery.Application.IServices;
using ElMomenNursery.Application.DTOs;
using ElMomenNursery.Domain.Abstractions;
using ElMomenNursery.Domain.Entities;
using ElMomenNursery.Infrastructure.Persistence;
using ElMomenNursery.Infrastructure.Security;
using ElMomenNursery.Infrastructure.Configuration;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace ElMomenNursery.Tests;

public sealed class AccountManagementTests
{
    [Fact]
    public async Task Account_results_report_permission_validation_duplicate_and_success_message()
    {
        await using var db = await CreateDb();
        await AuthSeed.InitializeAsync(db);
        var service = new LocalAccountManagementService(db, new TestSessionManager(null), new TestPermissionService(), NullLogger<LocalAccountManagementService>.Instance);
        var roles = await service.GetRolesAsync();
        Assert.True(roles.IsSuccess);
        var role = roles.Value.Single(x => x.Name == "Teacher");

        var weakPassword = await service.CreateAccountAsync("teacher-one", "معلمة", "weak", role.Id);
        Assert.Equal(AccountErrors.WeakPassword, weakPassword.Error);

        var created = await service.CreateAccountAsync("teacher-one", "معلمة", "Password12345", role.Id);
        Assert.True(created.IsSuccess);
        Assert.Equal(AccountErrors.Created.Description, created.Message);
        Assert.Equal(AccountErrors.DuplicateUsername,
            (await service.CreateAccountAsync("teacher-one", "معلمة أخرى", "Password12345", role.Id)).Error);

        var denied = new LocalAccountManagementService(db, new TestSessionManager(null), new TestPermissionService("Users.View"), NullLogger<LocalAccountManagementService>.Instance);
        Assert.Equal(AccountErrors.PermissionDenied, (await denied.GetAccountsAsync()).Error);
    }

    [Fact]
    public async Task Role_reassignment_keeps_roles_that_remain_assigned()
    {
        await using var db = await CreateDb();
        await AuthSeed.InitializeAsync(db);
        var roles = await db.Roles.Where(x => x.Name == "Teacher" || x.Name == "Accountant").ToListAsync();
        var kept = roles.Single(x => x.Name == "Teacher");
        var removed = roles.Single(x => x.Name == "Accountant");
        var user = new UserAccount
        {
            Username = "role-test", UsernameNormalized = "ROLE-TEST", FullName = "اختبار الأدوار",
            PasswordHash = "hash", Role = kept, RoleId = kept.Id
        };
        user.UserRoles.Add(new UserRole { User = user, UserId = user.Id, Role = kept, RoleId = kept.Id });
        user.UserRoles.Add(new UserRole { User = user, UserId = user.Id, Role = removed, RoleId = removed.Id });
        db.UserAccounts.Add(user); await db.SaveChangesAsync();
        var service = new LocalAccountManagementService(db, new TestSessionManager(null), new TestPermissionService(),
            NullLogger<LocalAccountManagementService>.Instance);

        var result = await service.SetUserRolesAsync(user.Id, [kept.Id]);

        Assert.True(result.IsSuccess);
        var remainingRoles = await db.UserRoles.Where(x => x.UserId == user.Id).Select(x => x.RoleId).ToListAsync();
        Assert.Equal([kept.Id], remainingRoles);
        Assert.Equal(kept.Id, (await db.UserAccounts.SingleAsync(x => x.Id == user.Id)).RoleId);
    }

    [Fact]
    public async Task Expired_lockout_resets_attempt_count_before_checking_password()
    {
        await using var db = await CreateDb();
        await AuthSeed.InitializeAsync(db);
        var role = await db.Roles.SingleAsync(x => x.Name == "Teacher");
        var user = new UserAccount
        {
            Username = "expired-lockout", UsernameNormalized = "EXPIRED-LOCKOUT", FullName = "اختبار القفل",
            PasswordHash = "", Role = role, RoleId = role.Id, FailedLoginAttempts = 4,
            LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(-1)
        };
        user.PasswordHash = new PasswordHasher<UserAccount>().HashPassword(user, "CorrectPassword123");
        db.UserAccounts.Add(user); await db.SaveChangesAsync();
        var auth = new LocalAuthService(db, new TestSessionManager(null), Options.Create(new AuthSecurityOptions()),
            NullLogger<LocalAuthService>.Instance);

        var result = await auth.LoginAsync(user.Username, "WrongPassword123");

        Assert.Equal(CommonErrors.InvalidCredentials, result.Error);
        var saved = await db.UserAccounts.SingleAsync(x => x.Id == user.Id);
        Assert.Equal(1, saved.FailedLoginAttempts);
        Assert.Null(saved.LockoutEnd);
    }

    [Fact]
    public async Task Empty_password_hash_is_not_recognized_as_a_valid_hash()
    {
        await using var db = await CreateDb();
        await AuthSeed.InitializeAsync(db);
        var role = await db.Roles.FirstAsync();
        db.UserAccounts.Add(new UserAccount
        {
            Username = "empty-hash", UsernameNormalized = "EMPTY-HASH", FullName = "حساب اختبار",
            PasswordHash = string.Empty, Role = role, RoleId = role.Id
        });
        await db.SaveChangesAsync();
        var auth = new LocalAuthService(db, new TestSessionManager(null), Options.Create(new AuthSecurityOptions()),
            NullLogger<LocalAuthService>.Instance);

        var result = await auth.NeedsInitialAdministratorSetupAsync();

        Assert.True(result.IsSuccess);
        Assert.True(result.Value);
    }

    [Fact]
    public async Task Login_loads_permissions_from_primary_role_without_a_duplicate_user_role()
    {
        await using var db = await CreateDb(); await AuthSeed.InitializeAsync(db);
        var role = await db.Roles.Include(x => x.RolePermissions).ThenInclude(x => x.Permission).SingleAsync(x => x.Name == "Teacher");
        var permission = await db.Permissions.SingleAsync(x => x.Code == "Inventory.View");
        if (!role.RolePermissions.Any(x => x.PermissionId == permission.Id))
            db.RolePermissions.Add(new RolePermission { RoleId = role.Id, PermissionId = permission.Id });
        var user = new UserAccount { Username = "role-only", UsernameNormalized = "ROLE-ONLY", FullName = "مستخدم الدور", Role = role, RoleId = role.Id, PasswordHash = "" };
        user.PasswordHash = new PasswordHasher<UserAccount>().HashPassword(user, "ValidPassword123");
        db.UserAccounts.Add(user); await db.SaveChangesAsync();
        Assert.Empty(await db.UserRoles.Where(x => x.UserId == user.Id).ToListAsync());
        var session = new TestSessionManager(null);
        var auth = new LocalAuthService(db, session, Options.Create(new AuthSecurityOptions()), NullLogger<LocalAuthService>.Instance);

        var result = await auth.LoginAsync(user.Username, "ValidPassword123");

        Assert.True(result.IsSuccess);
        Assert.True(session.CurrentUser!.HasPermission("Inventory.View"));
    }

    [Fact]
    public async Task Update_account_changes_identity_roles_active_state_and_optional_password()
    {
        await using var db = await CreateDb(); await AuthSeed.InitializeAsync(db);
        var teacher = await db.Roles.SingleAsync(x => x.Name == "Teacher");
        var accountant = await db.Roles.SingleAsync(x => x.Name == "Accountant");
        var session = new TestSessionManager(null);
        var service = new LocalAccountManagementService(db, session, new TestPermissionService(), NullLogger<LocalAccountManagementService>.Instance);
        Assert.True((await service.CreateAccountAsync("teacher-one", "معلمة أولى", "ValidPassword123", teacher.Id)).IsSuccess);
        var account = await db.UserAccounts.SingleAsync(x => x.Username == "teacher-one");
        var employee = new Employee { FullName = "موظفة مرتبطة", NationalIdNumber = "12345678901234", Address = "عنوان", Phone = "01000000000", JobDesignation = "إدارية", HireDate = new DateOnly(2020, 1, 1) };
        db.Employees.Add(employee);
        account.FailedLoginAttempts = 3; account.LockoutEnd = DateTimeOffset.UtcNow.AddMinutes(3); await db.SaveChangesAsync();

        var updated = await service.UpdateAccountAsync(account.Id, new UpdateAccountDto("teacher-renamed", "معلمة محدثة", false,
            [accountant.Id], "NewPassword123", employee.Id));

        Assert.True(updated.IsSuccess);
        var saved = await db.UserAccounts.Include(x => x.UserRoles).SingleAsync(x => x.Id == account.Id);
        Assert.Equal("teacher-renamed", saved.Username); Assert.Equal("TEACHER-RENAMED", saved.UsernameNormalized);
        Assert.Equal("معلمة محدثة", saved.FullName); Assert.False(saved.IsActive); Assert.Equal(employee.Id, saved.EmployeeId); Assert.Equal(accountant.Id, saved.RoleId);
        Assert.Equal(accountant.Id, Assert.Single(saved.UserRoles).RoleId); Assert.Equal(0, saved.FailedLoginAttempts); Assert.Null(saved.LockoutEnd);
        Assert.Contains(await db.AuthenticationAuditLogs.ToListAsync(), x => x.Action == "AccountUpdated");
        Assert.True(new PasswordHasher<UserAccount>().VerifyHashedPassword(saved, saved.PasswordHash, "NewPassword123") != PasswordVerificationResult.Failed);
        Assert.True((await service.CreateAccountAsync("teacher-two", "معلمة ثانية", "ValidPassword123", teacher.Id)).IsSuccess);
        var second = await db.UserAccounts.SingleAsync(x => x.Username == "teacher-two");
        Assert.Equal(AccountErrors.EmployeeAlreadyLinked, (await service.UpdateAccountAsync(second.Id,
            new UpdateAccountDto(second.Username, second.FullName, true, [teacher.Id], EmployeeId: employee.Id))).Error);
    }

    [Fact]
    public async Task Updating_the_current_account_refreshes_its_session_roles()
    {
        await using var db = await CreateDb(); await AuthSeed.InitializeAsync(db);
        var teacher = await db.Roles.Include(x => x.RolePermissions).ThenInclude(x => x.Permission).SingleAsync(x => x.Name == "Teacher");
        var accountant = await db.Roles.SingleAsync(x => x.Name == "Accountant");
        var managePermission = await db.Permissions.SingleAsync(x => x.Code == "Users.Manage");
        db.RolePermissions.Add(new RolePermission { RoleId = teacher.Id, PermissionId = managePermission.Id });
        var account = new UserAccount { Username = "self-edit", UsernameNormalized = "SELF-EDIT", FullName = "مدير", PasswordHash = "hash", Role = teacher, RoleId = teacher.Id };
        account.UserRoles.Add(new UserRole { User = account, UserId = account.Id, Role = teacher, RoleId = teacher.Id });
        db.UserAccounts.Add(account); await db.SaveChangesAsync();
        var session = new TestSessionManager(new UserSession(account.Id, account.Username, account.FullName, null,
            new HashSet<string> { "Teacher" }, new HashSet<string> { "Users.Manage" }));
        var service = new LocalAccountManagementService(db, session, new LocalPermissionService(db, session), NullLogger<LocalAccountManagementService>.Instance);

        var result = await service.UpdateAccountAsync(account.Id, new UpdateAccountDto(account.Username, account.FullName, true, [accountant.Id]));

        Assert.True(result.IsSuccess);
        Assert.Contains("Accountant", session.CurrentUser!.Roles);
    }

    [Fact]
    public async Task Account_update_rejects_duplicate_username_weak_password_and_self_deactivation()
    {
        await using var db = await CreateDb(); await AuthSeed.InitializeAsync(db);
        var role = await db.Roles.SingleAsync(x => x.Name == "Teacher");
        var service = new LocalAccountManagementService(db, new TestSessionManager(null), new TestPermissionService(), NullLogger<LocalAccountManagementService>.Instance);
        Assert.True((await service.CreateAccountAsync("teacher-one", "الأولى", "ValidPassword123", role.Id)).IsSuccess);
        Assert.True((await service.CreateAccountAsync("teacher-two", "الثانية", "ValidPassword123", role.Id)).IsSuccess);
        var one = await db.UserAccounts.SingleAsync(x => x.Username == "teacher-one");
        var two = await db.UserAccounts.SingleAsync(x => x.Username == "teacher-two");
        Assert.Equal(AccountErrors.DuplicateUsername, (await service.UpdateAccountAsync(two.Id,
            new UpdateAccountDto(one.Username, two.FullName, true, [role.Id]))).Error);
        Assert.Equal(AccountErrors.WeakPassword, (await service.UpdateAccountAsync(two.Id,
            new UpdateAccountDto(two.Username, two.FullName, true, [role.Id], "weak"))).Error);
        var actorSession = new TestSessionManager(new UserSession(two.Id, two.Username, two.FullName, null,
            new HashSet<string>(), new HashSet<string>()));
        var selfService = new LocalAccountManagementService(db, actorSession, new TestPermissionService(), NullLogger<LocalAccountManagementService>.Instance);
        Assert.Equal(AccountErrors.InvalidRequest, (await selfService.UpdateAccountAsync(two.Id,
            new UpdateAccountDto(two.Username, two.FullName, false, [role.Id]))).Error);
    }

    [Fact]
    public async Task Delete_account_rejects_self_and_last_admin_but_preserves_history_for_other_users()
    {
        await using var db = await CreateDb(); await AuthSeed.InitializeAsync(db);
        var adminRole = await db.Roles.SingleAsync(x => x.Name == "Admin");
        var teacherRole = await db.Roles.SingleAsync(x => x.Name == "Teacher");
        var actor = new UserAccount { Username = "actor-manager", UsernameNormalized = "ACTOR-MANAGER", FullName = "مدير", PasswordHash = "hash", Role = teacherRole, RoleId = teacherRole.Id };
        var lastAdmin = new UserAccount { Username = "last-admin", UsernameNormalized = "LAST-ADMIN", FullName = "مسؤول أخير", PasswordHash = "hash", Role = adminRole, RoleId = adminRole.Id };
        var target = new UserAccount { Username = "delete-me", UsernameNormalized = "DELETE-ME", FullName = "حساب للحذف", PasswordHash = "hash", Role = teacherRole, RoleId = teacherRole.Id };
        db.UserAccounts.AddRange(actor, lastAdmin, target); await db.SaveChangesAsync();
        db.AuthenticationAuditLogs.Add(new AuthenticationAuditLog { UserId = target.Id, Username = target.Username, Action = "HistoricalAction", Success = true });
        await db.SaveChangesAsync();
        var session = new TestSessionManager(new UserSession(actor.Id, actor.Username, actor.FullName, null,
            new HashSet<string> { "Teacher" }, new HashSet<string> { "Users.Manage" }));
        var service = new LocalAccountManagementService(db, session, new TestPermissionService(), NullLogger<LocalAccountManagementService>.Instance);

        Assert.Equal(AccountErrors.SelfDeleteNotAllowed, (await service.DeleteAccountAsync(actor.Id)).Error);
        Assert.Equal(AccountErrors.LastAdministrator, (await service.UpdateAccountAsync(lastAdmin.Id,
            new UpdateAccountDto(lastAdmin.Username, lastAdmin.FullName, false, [adminRole.Id]))).Error);
        Assert.Equal(AccountErrors.LastAdministrator, (await service.DeleteAccountAsync(lastAdmin.Id)).Error);
        var deleted = await service.DeleteAccountAsync(target.Id);
        Assert.True(deleted.IsSuccess); Assert.Equal(AccountErrors.Deleted.Description, deleted.Message);
        Assert.False(await db.UserAccounts.AnyAsync(x => x.Id == target.Id));
        Assert.Null((await db.AuthenticationAuditLogs.SingleAsync(x => x.Action == "HistoricalAction")).UserId);
        Assert.Contains(await db.AuthenticationAuditLogs.ToListAsync(), x => x.Action == "AccountDeleted");
    }

    private static async Task<NurseryDbContext> CreateDb()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var options = new DbContextOptionsBuilder<NurseryDbContext>().UseSqlite(connection).Options;
        var db = new NurseryDbContext(options);
        await db.Database.EnsureCreatedAsync();
        return db;
    }
}
