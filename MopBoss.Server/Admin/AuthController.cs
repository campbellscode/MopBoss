using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using QRCoder;

namespace MopBoss.Server.Admin;

public record SignInRequest([Required, MaxLength(254)] string Email, [Required, MaxLength(512)] string Password, bool Remember);
public record CodeRequest([Required, MaxLength(32)] string Code, bool Remember);
public record EmailRequest([Required, MaxLength(254)] string Email);
public record LinkPasswordRequest([Required] Guid UserId, [Required, MaxLength(2048)] string Token, [Required, MaxLength(512)] string Password);
public record PasswordConfirmRequest([Required, MaxLength(512)] string Password);

public record SessionUser(string Name, string Email, string[] Roles, string[] Permissions);
public record SessionState(string State, SessionUser? User);
/// <summary>The key to type in, the otpauth link, and the same link as a QR code (PNG data URI drawn on this server).</summary>
public record AuthenticatorSetup(string SharedKey, string Uri, string QrCode, bool AlreadyEnabled);

/// <summary>
/// Command Center sign-in. Built on ASP.NET Core Identity's SignInManager and UserManager; no
/// custom crypto or protocol. Failure messages are deliberately the same whether or not an
/// account exists, and whether a password was wrong or the account is paused.
/// </summary>
[ApiController]
[Route("api/admin/auth")]
public class AuthController(
    SignInManager<AdminUser> signIn,
    UserManager<AdminUser> users,
    AdminSessions sessions,
    AuditLog audit,
    AccountEmailQueue emails,
    IPasswordHasher<AdminUser> hasher,
    IOptions<AdminOptions> admin) : ControllerBase
{
    public const string SetupPurpose = "AccountSetup";
    public const string SignInFailed =
        "We couldn't sign you in with those details. Check them and try again. After several tries, sign-in pauses for 15 minutes.";
    public const string CodeFailed = "That code didn't work. Use the newest code from your authenticator app.";
    public const string LinkInvalid = "This link has expired or has already been used. Ask for a new one.";
    public const string ForgotAccepted = "If that email belongs to an account, a reset link is on its way.";

    private static readonly Lazy<string> DummyHash = new(() =>
        new PasswordHasher<AdminUser>().HashPassword(new AdminUser(), Guid.NewGuid().ToString()));

    /// <summary>Issues the antiforgery token the admin app sends back on every change.</summary>
    [HttpGet("/api/admin/antiforgery")]
    [AllowAnonymous]
    public IActionResult Antiforgery([FromServices] IAntiforgery antiforgery) =>
        Ok(new { token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });

    [HttpGet("session")]
    [AllowAnonymous]
    public async Task<SessionState> Session()
    {
        if (User.Identity?.IsAuthenticated == true && await users.GetUserAsync(User) is { } user)
        {
            if (IsMfa(User)) return new SessionState("signed-in", await Describe(user));
            if (!user.TwoFactorEnabled) return new SessionState("mfa-setup", await Describe(user));
        }
        if (await signIn.GetTwoFactorAuthenticationUserAsync() is not null) return new SessionState("code-required", null);
        return new SessionState("signed-out", null);
    }

    [HttpPost("sign-in")]
    [AllowAnonymous]
    [EnableRateLimiting(AdminSetup.AuthRateLimitPolicy)]
    public async Task<IActionResult> SignIn(SignInRequest body)
    {
        await signIn.SignOutAsync();
        var user = await users.FindByEmailAsync(body.Email.Trim());
        if (user is null)
        {
            // Same work as a real check, so timing doesn't reveal which emails have accounts.
            hasher.VerifyHashedPassword(new AdminUser(), DummyHash.Value, body.Password);
            await audit.WriteAsync("auth.sign-in", false, summary: "No matching account");
            return Unauthorized(Problem401(SignInFailed));
        }

        // Two-step setup not finished: each new setup session gets a fresh key, so a key seen in an
        // earlier, abandoned setup (or a screenshot of it) never works. Only once the password is
        // proven, and before the cookie is issued, because it changes the security stamp.
        if (!user.TwoFactorEnabled && !await users.IsLockedOutAsync(user) && await users.CheckPasswordAsync(user, body.Password))
            await users.ResetAuthenticatorKeyAsync(user);

        var result = await signIn.PasswordSignInAsync(user, body.Password, body.Remember, lockoutOnFailure: true);
        if (result.RequiresTwoFactor)
        {
            await audit.WriteAsync("auth.password", true, user.Id, summary: "Password accepted; two-step code required");
            return Ok(new SessionState("code-required", null));
        }
        if (result.Succeeded)
        {
            // Only possible before two-step sign-in is set up; that session can do nothing else.
            await audit.WriteAsync("auth.password", true, user.Id, summary: "Password accepted; two-step setup required");
            return Ok(new SessionState("mfa-setup", await Describe(user)));
        }
        await audit.WriteAsync("auth.sign-in", false, user.Id,
            summary: result.IsLockedOut ? "Paused after repeated failures" : result.IsNotAllowed ? "Account not set up" : "Wrong password");
        return Unauthorized(Problem401(SignInFailed));
    }

    [HttpPost("two-factor")]
    [AllowAnonymous]
    [EnableRateLimiting(AdminSetup.AuthRateLimitPolicy)]
    public async Task<IActionResult> TwoFactor(CodeRequest body)
    {
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user is null) return Unauthorized(Problem401("Your sign-in timed out. Please start again."));
        var code = Digits(body.Code);
        var result = await signIn.TwoFactorAuthenticatorSignInAsync(code, body.Remember, rememberClient: false);
        await audit.WriteAsync("auth.two-factor", result.Succeeded, user.Id,
            summary: result.Succeeded ? "Signed in" : result.IsLockedOut ? "Paused after repeated failures" : "Wrong code");
        return result.Succeeded ? Ok(new SessionState("signed-in", await Describe(user))) : Unauthorized(Problem401(CodeFailed));
    }

    [HttpPost("recovery-code")]
    [AllowAnonymous]
    [EnableRateLimiting(AdminSetup.AuthRateLimitPolicy)]
    public async Task<IActionResult> RecoveryCode(CodeRequest body)
    {
        var user = await signIn.GetTwoFactorAuthenticationUserAsync();
        if (user is null) return Unauthorized(Problem401("Your sign-in timed out. Please start again."));
        var result = await signIn.TwoFactorRecoveryCodeSignInAsync(body.Code.Replace(" ", "").Trim());
        var left = await users.CountRecoveryCodesAsync(user);
        await audit.WriteAsync("auth.recovery-code", result.Succeeded, user.Id,
            summary: result.Succeeded ? $"Signed in with a recovery code; {left} left" : "Wrong recovery code");
        return result.Succeeded
            ? Ok(new SessionState("signed-in", await Describe(user)))
            : Unauthorized(Problem401("That recovery code didn't work. Each code works only once."));
    }

    /// <summary>Always answers the same way. A reset never skips two-step sign-in.</summary>
    [HttpPost("forgot")]
    [AllowAnonymous]
    [EnableRateLimiting(AdminSetup.AuthRateLimitPolicy)]
    public async Task<IActionResult> Forgot(EmailRequest body)
    {
        var user = await users.FindByEmailAsync(body.Email.Trim());
        if (user is not null && user.EmailConfirmed && !AdminAccounts.IsDisabled(user) && await users.HasPasswordAsync(user))
        {
            var token = await users.GeneratePasswordResetTokenAsync(user);
            emails.Enqueue(new AccountEmail(AccountEmailKind.PasswordReset, user.Email!, user.DisplayName, Link("reset", user.Id, token)));
            await audit.WriteAsync("auth.reset-requested", true, user.Id);
        }
        else
        {
            await audit.WriteAsync("auth.reset-requested", false, summary: "No matching account");
        }
        return Accepted(new { message = ForgotAccepted });
    }

    [HttpPost("reset")]
    [AllowAnonymous]
    [EnableRateLimiting(AdminSetup.AuthRateLimitPolicy)]
    public async Task<IActionResult> Reset(LinkPasswordRequest body)
    {
        var user = await users.FindByIdAsync(body.UserId.ToString());
        if (user is null || AdminAccounts.IsDisabled(user)) return BadRequest(Problem400(LinkInvalid));
        var result = await users.ResetPasswordAsync(user, body.Token, body.Password);
        if (!result.Succeeded)
        {
            await audit.WriteAsync("auth.reset", false, user.Id, summary: string.Join(",", result.Errors.Select(e => e.Code)));
            return BadRequest(PasswordProblem(result, LinkInvalid));
        }
        await sessions.RevokeAllAsync(user.Id);
        emails.Enqueue(new AccountEmail(AccountEmailKind.PasswordChanged, user.Email!, user.DisplayName, null));
        await audit.WriteAsync("auth.reset", true, user.Id, summary: "Password reset; all devices signed out");
        return Ok(new { message = "Your password has been changed. Sign in with it and your authenticator app." });
    }

    /// <summary>Finishes an account created by the owner-provisioning command: sets the first password.</summary>
    [HttpPost("setup")]
    [AllowAnonymous]
    [EnableRateLimiting(AdminSetup.AuthRateLimitPolicy)]
    public async Task<IActionResult> Setup(LinkPasswordRequest body)
    {
        var user = await users.FindByIdAsync(body.UserId.ToString());
        if (user is null || await users.HasPasswordAsync(user) || AdminAccounts.IsDisabled(user)
            || !await users.VerifyUserTokenAsync(user, TokenOptions.DefaultProvider, SetupPurpose, body.Token))
        {
            await audit.WriteAsync("auth.setup", false, user?.Id, summary: "Invalid or used link");
            return BadRequest(Problem400(LinkInvalid));
        }
        // A fresh authenticator key for this setup (never one left from an earlier attempt), created
        // now so that showing it later never changes anything.
        await users.ResetAuthenticatorKeyAsync(user);
        var result = await users.AddPasswordAsync(user, body.Password); // also changes the security stamp: the link is now spent
        if (!result.Succeeded) return BadRequest(PasswordProblem(result, LinkInvalid));
        user.EmailConfirmed = true;
        await users.UpdateAsync(user);
        await signIn.SignInAsync(user, isPersistent: false); // password-only: can only set up two-step sign-in
        await audit.WriteAsync("auth.setup", true, user.Id, summary: "Password set");
        return Ok(new SessionState("mfa-setup", await Describe(user)));
    }

    [HttpGet("mfa")]
    [Authorize(Policy = AdminPolicies.AnySignIn)]
    public async Task<IActionResult> AuthenticatorKey()
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        if (user.TwoFactorEnabled && !IsMfa(User)) return Forbid();
        // Read-only: the key is created at account setup (or by "Set up on a new phone").
        var key = await users.GetAuthenticatorKeyAsync(user);
        if (string.IsNullOrEmpty(key))
            return Conflict(Problem400("Setup needs to start again. Ask for a new setup link."));
        return Ok(Authenticator(user, key, user.TwoFactorEnabled));
    }

    /// <summary>Confirms the authenticator app. First time: turns two-step sign-in on and returns recovery codes.</summary>
    [HttpPost("mfa/confirm")]
    [Authorize(Policy = AdminPolicies.AnySignIn)]
    public async Task<IActionResult> ConfirmAuthenticator(CodeRequest body)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        if (user.TwoFactorEnabled && !IsMfa(User)) return Forbid();
        var ok = await users.VerifyTwoFactorTokenAsync(user, users.Options.Tokens.AuthenticatorTokenProvider, Digits(body.Code));
        if (!ok) return BadRequest(Problem400(CodeFailed));

        if (user.TwoFactorEnabled)
        {
            await audit.WriteAsync("mfa.replaced", true, user.Id, summary: "New authenticator app confirmed");
            return Ok(new { recoveryCodes = (string[]?)null });
        }
        await users.SetTwoFactorEnabledAsync(user, true);
        var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10))!.ToArray();
        // Replace the password-only session with a full one.
        await RevokeCurrent(user.Id);
        await signIn.SignInWithClaimsAsync(user, isPersistent: false, [new Claim(AdminClaims.AuthMethod, AdminClaims.MfaMethod)]);
        await audit.WriteAsync("mfa.enabled", true, user.Id, summary: "Two-step sign-in turned on; 10 recovery codes issued");
        return Ok(new { recoveryCodes = codes });
    }

    /// <summary>"Set up on a new phone": needs the password; the old app stops working immediately.</summary>
    [HttpPost("mfa/replace")]
    [Authorize(Policy = AdminPolicies.Mfa)]
    public async Task<IActionResult> ReplaceAuthenticator(PasswordConfirmRequest body)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        if (!await users.CheckPasswordAsync(user, body.Password))
        {
            await audit.WriteAsync("mfa.replace", false, user.Id, summary: "Wrong password");
            return BadRequest(Problem400("That password isn't right."));
        }
        await users.ResetAuthenticatorKeyAsync(user);
        await RefreshKeepingDevice(user);
        await audit.WriteAsync("mfa.replace", true, user.Id, summary: "New authenticator key issued");
        return Ok(Authenticator(user, (await users.GetAuthenticatorKeyAsync(user))!, alreadyEnabled: true));
    }

    [HttpPost("mfa/recovery-codes")]
    [Authorize(Policy = AdminPolicies.Mfa)]
    public async Task<IActionResult> NewRecoveryCodes(PasswordConfirmRequest body)
    {
        var user = await users.GetUserAsync(User);
        if (user is null) return Unauthorized();
        if (!await users.CheckPasswordAsync(user, body.Password)) return BadRequest(Problem400("That password isn't right."));
        var codes = (await users.GenerateNewTwoFactorRecoveryCodesAsync(user, 10))!.ToArray();
        await audit.WriteAsync("mfa.recovery-codes", true, user.Id, summary: "10 new recovery codes; old ones cancelled");
        return Ok(new { recoveryCodes = codes });
    }

    [HttpPost("sign-out")]
    [AllowAnonymous]
    public async Task<IActionResult> SignOutCurrent()
    {
        if (AdminSessions.TryIds(User, out var userId, out var sessionId))
        {
            await sessions.RevokeAsync(userId, sessionId);
            await audit.WriteAsync("auth.sign-out", true, userId);
        }
        await signIn.SignOutAsync();
        return Ok(new SessionState("signed-out", null));
    }

    // ------------------------------------------------------------------ helpers
    internal static bool IsMfa(ClaimsPrincipal user) => user.HasClaim(AdminClaims.AuthMethod, AdminClaims.MfaMethod);

    private async Task RevokeCurrent(Guid userId)
    {
        if (AdminSessions.CurrentSessionId(User) is { } sid) await sessions.RevokeAsync(userId, sid);
    }

    /// <summary>The security stamp changed: re-issue this device's cookie (as a new session) and end the old one.</summary>
    private async Task RefreshKeepingDevice(AdminUser user)
    {
        // SignInManager replaces HttpContext.User, so note the old session first.
        var old = AdminSessions.CurrentSessionId(User);
        await signIn.RefreshSignInAsync(user);
        if (old is { } sid) await sessions.RevokeAsync(user.Id, sid);
    }

    private async Task<SessionUser> Describe(AdminUser user)
    {
        var roles = (await users.GetRolesAsync(user)).ToArray();
        return new SessionUser(user.DisplayName, user.Email ?? "", roles,
            roles.SelectMany(Permissions.ForRole).Distinct().ToArray());
    }

    private string Link(string page, Guid userId, string token) => BuildLink(admin.Value, page, userId, token);

    /// <summary>
    /// The token travels in the URL fragment (after #), which browsers never send to servers,
    /// so it can't end up in web server or proxy access logs.
    /// </summary>
    public static string BuildLink(AdminOptions options, string page, Guid userId, string token) =>
        $"{(options.PublicOrigin ?? "").TrimEnd('/')}/admin/{page}#u={userId}&t={Uri.EscapeDataString(token)}";

    private static AuthenticatorSetup Authenticator(AdminUser user, string key, bool alreadyEnabled)
    {
        var formatted = new StringBuilder();
        for (var i = 0; i < key.Length; i += 4) formatted.Append(key.AsSpan(i, Math.Min(4, key.Length - i))).Append(' ');
        var issuer = UrlEncoder.Default.Encode(AccountEmailTemplates.Product);
        var uri = $"otpauth://totp/{issuer}:{UrlEncoder.Default.Encode(user.Email ?? "")}?secret={key}&issuer={issuer}&digits=6";
        return new AuthenticatorSetup(formatted.ToString().Trim().ToLowerInvariant(), uri, QrDataUri(uri), alreadyEnabled);
    }

    /// <summary>Drawn here (QRCoder's managed PNG encoder), so the secret never goes to a QR service.</summary>
    internal static string QrDataUri(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        return "data:image/png;base64," + Convert.ToBase64String(new PngByteQRCode(data).GetGraphic(6));
    }

    private static string Digits(string code) => new(code.Where(char.IsDigit).ToArray());

    internal static ProblemDetails Problem400(string detail) => new() { Status = 400, Title = "That didn't work", Detail = detail };
    internal static ProblemDetails Problem401(string detail) => new() { Status = 401, Title = "Not signed in", Detail = detail };

    /// <summary>Friendly password rules; anything else (e.g. a bad link) becomes <paramref name="otherwise"/>.</summary>
    internal static ProblemDetails PasswordProblem(IdentityResult result, string otherwise)
    {
        var codes = result.Errors.Select(e => e.Code).ToHashSet();
        var detail =
            codes.Contains("PasswordTooShort") ? "Use at least 12 characters. A short sentence works well." :
            codes.Contains("PasswordRequiresUniqueChars") ? "Use a few more different characters." :
            codes.Contains("PasswordMismatch") ? "Your current password isn't right." :
            otherwise;
        return Problem400(detail);
    }
}
