using System.Security.Claims;
using Microsoft.AspNetCore.Identity;

namespace MopBoss.Server.Admin;

/// <summary>A Command Center account. Created only by the owner-provisioning command; there is no sign-up.</summary>
public class AdminUser : IdentityUser<Guid>
{
    public string DisplayName { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
}

public class AdminRole : IdentityRole<Guid>
{
    public AdminRole() { }
    public AdminRole(string name) : base(name) { }
}

/// <summary>One signed-in device. Revoking it signs that device out on its next request.</summary>
public class AdminSession
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset LastSeenAtUtc { get; set; }
    public DateTimeOffset? RevokedAtUtc { get; set; }
    /// <summary>Coarse description such as "iPhone · Safari". Never the full user agent.</summary>
    public string Device { get; set; } = "";
    /// <summary>Truncated client address (IPv4 /24, IPv6 /48), for recognising devices only.</summary>
    public string? Network { get; set; }
}

/// <summary>
/// Append-only record of administrative and security actions. Holds references and counts,
/// never customer contact details or secrets. The runtime identity can insert and read it,
/// not change or delete it. Retention: see database/retention.sql.
/// </summary>
public class AdminAuditEvent
{
    public long Id { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; }
    public Guid? ActorUserId { get; set; }
    public required string Action { get; set; }
    public string? TargetType { get; set; }
    public string? TargetId { get; set; }
    public string? Summary { get; set; }
    public bool Succeeded { get; set; }
    public string? Network { get; set; }
}

public static class AdminLimits
{
    public const int DisplayName = 80;
    public const int Device = 80;
    public const int Network = 45;
    public const int AuditAction = 60;
    public const int AuditTarget = 60;
    public const int AuditSummary = 400;
}

public static class AdminRoles
{
    /// <summary>The developer / system administrator: everything, including people and security.</summary>
    public const string SuperAdmin = "SuperAdmin";
    /// <summary>Linda: runs the whole business website, but not people, security or system settings.</summary>
    public const string Owner = "Owner";
    /// <summary>Defined for later; no Staff accounts exist at launch.</summary>
    public const string Staff = "Staff";
    public static readonly Guid OwnerId = Guid.Parse("8d4f6a52-1f0e-4c4b-9a55-0b1d3c7e2a01");
    public static readonly Guid StaffId = Guid.Parse("8d4f6a52-1f0e-4c4b-9a55-0b1d3c7e2a02");
    public static readonly Guid SuperAdminId = Guid.Parse("8d4f6a52-1f0e-4c4b-9a55-0b1d3c7e2a03");

    /// <summary>Roles that can be given to an account, most powerful first.</summary>
    public static readonly string[] Assignable = [SuperAdmin, Owner];

    public static string Label(string role) => role switch
    {
        SuperAdmin => "System administrator",
        Owner => "Owner",
        Staff => "Staff",
        _ => role,
    };
}

/// <summary>
/// Task-based permissions. Roles map to permissions here, in code, so a database edit cannot
/// grant new powers. Policies check permissions, never role names.
/// </summary>
public static class Permissions
{
    public const string RequestsView = "Requests.View";
    public const string RequestsEdit = "Requests.Edit";
    public const string AlertsResolve = "Alerts.Resolve";
    public const string ContentEdit = "Content.Edit";
    public const string ContentPublish = "Content.Publish";
    public const string MediaManage = "Media.Manage";
    /// <summary>System configuration (developer only).</summary>
    public const string SettingsManage = "Settings.Manage";
    /// <summary>Accounts, roles, invitations, account recovery and session revocation for others.</summary>
    public const string PeopleManage = "People.Manage";
    /// <summary>The full Command Center activity log (everyone can see their own security activity).</summary>
    public const string AuditView = "Audit.View";
    /// <summary>Job applications: read, change status, delete. Applicants' details are personal, so never Staff.</summary>
    public const string ApplicationsManage = "Applications.Manage";

    public static readonly string[] All =
        [RequestsView, RequestsEdit, AlertsResolve, ContentEdit, ContentPublish, MediaManage, ApplicationsManage, SettingsManage, PeopleManage, AuditView];

    /// <summary>Everything Linda needs to run the business website herself.</summary>
    public static readonly string[] Business =
        [RequestsView, RequestsEdit, AlertsResolve, ContentEdit, ContentPublish, MediaManage, ApplicationsManage];

    private static readonly Dictionary<string, string[]> ByRole = new()
    {
        [AdminRoles.SuperAdmin] = All,
        [AdminRoles.Owner] = Business,
        [AdminRoles.Staff] = [RequestsView, RequestsEdit, MediaManage],
    };

    public static IReadOnlySet<string> Of(ClaimsPrincipal user) =>
        ByRole.Where(r => user.IsInRole(r.Key)).SelectMany(r => r.Value).ToHashSet(StringComparer.Ordinal);

    public static bool Has(ClaimsPrincipal user, string permission) => Of(user).Contains(permission);

    public static string[] ForRole(string role) => ByRole.TryGetValue(role, out var p) ? p : [];
}

public static class AdminPolicies
{
    /// <summary>Signed in with password AND a second step. Required for everything except account setup.</summary>
    public const string Mfa = "admin:mfa";
    /// <summary>Signed in with a password only; used solely to finish setting up two-step sign-in.</summary>
    public const string AnySignIn = "admin:any";
    public static string For(string permission) => "perm:" + permission;
}

public static class AdminClaims
{
    public const string SessionId = "mb:sid";
    public const string AuthMethod = "amr";
    public const string MfaMethod = "mfa";
}
