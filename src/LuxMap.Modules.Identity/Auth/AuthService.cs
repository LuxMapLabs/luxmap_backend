using LuxMap.Modules.Identity.Profiles;
using LuxMap.Modules.Identity.Entities;
using LuxMap.Persistence.Conventions;
using LuxMap.Persistence;
using LuxMap.Shared.Contracts.Communes;
using LuxMap.Shared.Contracts.Enums;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace LuxMap.Modules.Identity.Auth;

public sealed class AuthService(
    LuxMapDbContext dbContext,
    AccessTokenIssuer accessTokenIssuer,
    JwtOptions options,
    WebAuthOptions webOptions,
    GoogleLoginOptions googleOptions,
    IGoogleIdTokenVerifier googleVerifier,
    ICommunePoleCenters poleCenters,
    TimeProvider timeProvider,
    ILogger<AuthService> logger)
{
    private readonly PasswordHasher<AppUser> passwordHasher = new();

    /// <param name="kind">Decided by the endpoint group that received the sign-in, and fixed for the
    /// whole chain from here on (Contract section 2.10.4).</param>
    /// <param name="supersededWebRefreshToken">The web cookie the browser sent with this sign-in, if any.
    /// A LIVE web token is revoked (reason <c>logout</c>) in the same transaction that opens the new
    /// chain; a missing, unknown, expired, revoked or mobile token is ignored. Only a SUCCESSFUL
    /// sign-in revokes anything.</param>
    public async Task<AuthResult> LoginAsync(
        string identifier,
        string password,
        RefreshTokenSessionKind kind,
        string? supersededWebRefreshToken,
        CancellationToken ct = default)
    {
        var user = await FindForSignInAsync(identifier, ct);

        if (user is null)
        {
            logger.LogWarning("Sign-in failed: no matching account.");
            return AuthResult.Fail(AuthFailure.InvalidCredentials);
        }

        // An invited account has no password yet (BE-33a). It fails exactly like a wrong password, so
        // sign-in reveals nothing about whether the invitation was accepted.
        if (user.PasswordHash is null)
        {
            logger.LogWarning("Sign-in failed for {UserId}: no password has been set yet.", user.UserId);
            return AuthResult.Fail(AuthFailure.InvalidCredentials);
        }

        var verification = passwordHasher.VerifyHashedPassword(user, user.PasswordHash, password ?? string.Empty);
        if (verification == PasswordVerificationResult.Failed)
        {
            logger.LogWarning("Sign-in failed for {UserId}: wrong password.", user.UserId);
            return AuthResult.Fail(AuthFailure.InvalidCredentials);
        }

        // Check the lock AFTER verifying the password: returning 403 earlier reveals that the account exists.
        if (user.IsLocked)
        {
            logger.LogWarning("Sign-in blocked for {UserId}: the account is locked.", user.UserId);
            return AuthResult.Fail(AuthFailure.AccountLocked);
        }

        return await OpenSignInChainAsync(user, kind, supersededWebRefreshToken, ct);
    }

    public async Task<AuthResult> GoogleSignInAsync(
        string idToken,
        RefreshTokenSessionKind kind,
        string? supersededWebRefreshToken,
        CancellationToken ct = default)
    {
        if (googleOptions.ClientIds.Length == 0)
        {
            return AuthResult.Fail(AuthFailure.InvalidCredentials);
        }

        var identity = await googleVerifier.VerifyAsync(idToken, ct);
        if (identity is null || !identity.EmailVerified || string.IsNullOrWhiteSpace(identity.Email))
        {
            logger.LogWarning("Google sign-in failed: invalid identity.");
            return AuthResult.Fail(AuthFailure.InvalidCredentials);
        }

        var user = await FindByEmailForSignInAsync(identity.Email.Trim().ToLowerInvariant(), ct);
        if (user is null || user.PasswordHash is null)
        {
            logger.LogWarning("Google sign-in failed: no eligible account.");
            return AuthResult.Fail(AuthFailure.InvalidCredentials);
        }

        if (user.IsLocked)
        {
            logger.LogWarning("Google sign-in failed: account locked.");
            return AuthResult.Fail(AuthFailure.AccountLocked);
        }

        var result = await OpenSignInChainAsync(user, kind, supersededWebRefreshToken, ct);
        if (result.Succeeded)
        {
            logger.LogInformation("Sign-in succeeded for {UserId}, method={Method}.", user.UserId, "google");
        }

        return result;
    }

    private async Task<AuthResult> OpenSignInChainAsync(
        AppUser user, RefreshTokenSessionKind kind, string? supersededWebRefreshToken, CancellationToken ct)
    {
        // One transaction: the superseded web session dies only if the new chain is actually opened.
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        if (await LockAndCheckInactiveCommuneAsync(user, ct))
        {
            return AuthResult.Fail(AuthFailure.CommuneInactive);
        }

        var now = timeProvider.GetUtcNow().UtcDateTime;

        if (!string.IsNullOrWhiteSpace(supersededWebRefreshToken))
        {
            await RevokeSupersededWebTokenAsync(supersededWebRefreshToken, now, ct);
        }

        // Every sign-in opens ONE new chain, so revoking this chain never touches another device.
        var chainId = Guid.NewGuid();
        var chainAbsoluteExpiry = ChainCeiling(kind, now);

        var refresh = await IssueRefreshTokenAsync(user.UserId, chainId, chainAbsoluteExpiry, kind, now, ct);
        await dbContext.SaveChangesAsync(ct);
        var tokens = await BuildTokensAsync(user, refresh.Entity, refresh.RawToken, ct);
        await transaction.CommitAsync(ct);

        logger.LogInformation(
            "Sign-in succeeded for {UserId}, opened {SessionKind} chain {ChainId}.", user.UserId, kind, chainId);
        return AuthResult.Success(tokens);
    }

    private async Task<AppUser?> FindForSignInAsync(string identifier, CancellationToken ct)
    {
        var normalized = (identifier ?? string.Empty).Trim().ToLowerInvariant();

        // Legacy usernames may contain @ and collide with another account's email. Username wins,
        // even when its password is wrong: never retry another account after password verification.
        var user = await dbContext.Set<AppUser>()
            .FirstOrDefaultAsync(candidate => candidate.Username.ToLower() == normalized, ct);
        return user ?? await FindByEmailForSignInAsync(normalized, ct);
    }

    private Task<AppUser?> FindByEmailForSignInAsync(string normalizedEmail, CancellationToken ct)
        // ix_app_user_email_lower is UNIQUE on lower(email), so at most one account can match.
        => dbContext.Set<AppUser>().FirstOrDefaultAsync(candidate => candidate.Email.ToLower() == normalizedEmail, ct);

    /// <summary>
    /// The signed-in user as the database has them RIGHT NOW, or <c>null</c> when the id names nobody.
    /// </summary>
    /// <remarks>
    /// Serves <c>GET /api/v1/auth/me</c>. It reads the row rather than the token's claims on purpose:
    /// the claims were fixed when the access token was issued and stay that way for 60 minutes, so an
    /// account that has just been given a commune would keep reporting the old scope. It also returns
    /// <c>full_name</c> and <c>email</c>, which the token never carried.
    /// <para>
    /// <c>null</c> means the subject in a still-valid token no longer exists — the controller answers
    /// 401 for that, because the credential has stopped identifying anyone.
    /// </para>
    /// </remarks>
    public async Task<CurrentUserResponse?> FindCurrentUserAsync(
        string userId, CancellationToken ct = default)
    {
        var user = await dbContext.Set<AppUser>().AsNoTracking()
            .FirstOrDefaultAsync(candidate => candidate.UserId == userId, ct);

        if (user is null)
        {
            return null;
        }

        var communeIds = await CommuneIdsForAsync(user, ct);
        var (communes, mapBounds) = await CommunesForAsync(user, communeIds, ct);
        return new CurrentUserResponse(
            user.UserId,
            user.Username,
            user.Email,
            user.FullName,
            ContractEnum.ToDbValue(user.Role),
            communeIds,
            communes,
            mapBounds,
            AvatarUrls.For(user),
            user.DateOfBirth, user.Gender, user.Address, user.PhoneNumber, user.IdentityNumber, user.IdentityType);
    }

    /// <summary>
    /// COMMUNE-BBOX: the caller's communes with their names and map frames — every commune for system-wide scope. The anchor
    /// table is never filtered (see <see cref="AdministrativeUnit"/>), so the ids decide, read from the same rows as the claim.
    /// MAP-CENTER: each centre, and the centre of the box around them, sit on the poles (<see cref="MapFocus"/>).
    /// </summary>
    private async Task<(IReadOnlyList<CommuneSummary> Communes, MapBounds? MapBounds)> CommunesForAsync(
        AppUser user, IReadOnlyList<string> communeIds, CancellationToken ct)
    {
        var query = dbContext.Set<AdministrativeUnit>().AsNoTracking();
        if (!user.HasSystemWideScope)
        {
            query = query.Where(unit => communeIds.Contains(unit.CommuneId));
        }

        // Prefixed ids are at least N digits, not exactly N: order by length before text (CLAUDE.md, Quy ước API).
        var units = await query
            .OrderBy(unit => unit.CreatedAt).ThenBy(unit => unit.CommuneId.Length).ThenBy(unit => unit.CommuneId)
            .ToListAsync(ct);
        var frames = units.Select(unit => (unit.CommuneId, unit.Name, Bbox: unit.GetBbox())).ToList();

        // Only a framed commune can open the map, so only those are asked for their poles.
        var poles = await poleCenters.CentersAsync(
            frames.Where(unit => unit.Bbox is not null).Select(unit => unit.CommuneId).ToList(), ct);
        var placed = frames
            .Select(unit => (unit.CommuneId, unit.Name, unit.Bbox, Poles: poles.GetValueOrDefault(unit.CommuneId)))
            .ToList();

        var communes = placed
            .Select(unit => new CommuneSummary(unit.CommuneId, unit.Name, unit.Bbox, MapFocus.Center(unit.Bbox, unit.Poles)))
            .ToList();
        return (communes, MapFocus.Bounds(placed.Select(unit => (unit.Bbox, unit.Poles))));
    }

    /// <param name="group">The endpoint group the token arrived at. A token issued by the other group
    /// is treated exactly like an unknown one: 401, nothing revoked, no reuse detection.</param>
    public async Task<AuthResult> RefreshAsync(
        string? refreshToken, AuthEndpointGroup group, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return AuthResult.Fail(AuthFailure.InvalidRefreshToken);
        }

        var hash = RefreshTokenGenerator.Hash(refreshToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;

        // The group filter runs IN the lookup, before any revoked/expired branch: a token of the other
        // group is never loaded, so it can neither be rotated nor trip reuse detection.
        var existing = await dbContext.Set<RefreshToken>()
            .Include(token => token.User)
            .Where(token => token.TokenHash == hash)
            .Where(group.Owns())
            .FirstOrDefaultAsync(ct);

        if (existing is null)
        {
            return AuthResult.Fail(AuthFailure.InvalidRefreshToken);
        }

        if (existing.RevokedAt is not null)
        {
            await HandleRevokedTokenAsync(existing, now, ct);
            return AuthResult.Fail(AuthFailure.InvalidRefreshToken);
        }

        if (existing.ExpiresAt <= now || existing.ChainAbsoluteExpiry <= now)
        {
            return AuthResult.Fail(AuthFailure.InvalidRefreshToken);
        }

        if (existing.User.IsLocked)
        {
            return AuthResult.Fail(AuthFailure.AccountLocked);
        }

        return await RotateAsync(existing, now, ct);
    }

    // Read and lock the row even when it is active, so a status update cannot slip between the
    // check and commit. FOR SHARE conflicts with the admin UPDATE while allowing other sign-ins.
    private async Task<bool> LockAndCheckInactiveCommuneAsync(AppUser user, CancellationToken ct)
        => user.Role == UserRole.FieldEngineer
            && await dbContext.Database.SqlQuery<bool>($"""
                SELECT NOT unit.is_active AS "Value"
                FROM app_user_commune AS assignment
                JOIN administrative_unit AS unit ON unit.commune_id = assignment.commune_id
                WHERE assignment.user_id = {user.UserId}
                FOR SHARE OF unit
                """).SingleOrDefaultAsync(ct);

    public async Task LogoutAsync(string? refreshToken, AuthEndpointGroup group, CancellationToken ct = default)
    {
        // Idempotent: an unknown or already-revoked token is not an error, and NEVER triggers theft
        // detection — an old client retrying is ordinary behaviour. A token of the other endpoint
        // group is not matched at all, so it stays alive.
        if (string.IsNullOrWhiteSpace(refreshToken))
        {
            return;
        }

        var hash = RefreshTokenGenerator.Hash(refreshToken);
        var now = timeProvider.GetUtcNow().UtcDateTime;

#pragma warning disable RS0030 // ExecuteUpdateAsync is banned — see BannedSymbols.txt
        // Justified, and NOT a candidate for rewriting. The ban exists because a bulk write skips the
        // ChangeTracker and therefore CommuneWriteGuard, so Contract section 7 goes unenforced.
        // RefreshToken is not ICommuneScoped: it has no commune_id, the guard never applied to it, and
        // there is nothing here for the ban to protect. BE-07's rotation additionally DEPENDS on the
        // row count a conditional UPDATE returns to settle concurrent refreshes — load-then-mutate
        // cannot express that without reintroducing the race.
        await dbContext.Set<RefreshToken>()
            .Where(token => token.TokenHash == hash && token.RevokedAt == null)
            .Where(group.Owns())
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.RevokedAt, now)
                    .SetProperty(token => token.RevokedReason, RefreshTokenRevocationReason.Logout),
                ct);
#pragma warning restore RS0030
    }

    /// <summary>
    /// Rotates inside ONE transaction. Concurrent refreshes are settled by a conditional UPDATE plus a
    /// row count: under READ COMMITTED the second request blocks until the first commits, then
    /// re-evaluates the predicate against the NEW row and matches 0 rows.
    /// The loser returns 401 and NEVER touches the token the winner just issued.
    /// </summary>
    private async Task<AuthResult> RotateAsync(RefreshToken current, DateTime now, CancellationToken ct)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(ct);
        if (await LockAndCheckInactiveCommuneAsync(current.User, ct))
        {
            return AuthResult.Fail(AuthFailure.CommuneInactive);
        }

#pragma warning disable RS0030 // RefreshToken is not ICommuneScoped — see the note above
        var claimed = await dbContext.Set<RefreshToken>()
            .Where(token => token.Id == current.Id && token.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.RevokedAt, now)
                    .SetProperty(token => token.RevokedReason, RefreshTokenRevocationReason.Rotation),
                ct);
#pragma warning restore RS0030

        if (claimed == 0)
        {
            // Another request already claimed this token. Issue nothing, revoke nothing.
            await transaction.RollbackAsync(ct);
            logger.LogInformation(
                "Concurrent refresh on token {TokenId}: this request lost, no new token issued.",
                current.Id);
            return AuthResult.Fail(AuthFailure.InvalidRefreshToken);
        }

        // The kind is COPIED from the token being replaced — never taken from the endpoint doing the
        // refresh. Switching kind takes a new sign-in, which opens a new chain.
        var issued = await IssueRefreshTokenAsync(
            current.UserId, current.ChainId, current.ChainAbsoluteExpiry, current.SessionKind, now, ct);
        await dbContext.SaveChangesAsync(ct);

#pragma warning disable RS0030 // RefreshToken is not ICommuneScoped — see the note above
        await dbContext.Set<RefreshToken>()
            .Where(token => token.Id == current.Id)
            .ExecuteUpdateAsync(
                setters => setters.SetProperty(token => token.ReplacedByTokenId, issued.Entity.Id),
                ct);
#pragma warning restore RS0030

        var tokens = await BuildTokensAsync(current.User, issued.Entity, issued.RawToken, ct);
        await transaction.CommitAsync(ct);

        return AuthResult.Success(tokens);
    }

    private async Task HandleRevokedTokenAsync(RefreshToken token, DateTime now, CancellationToken ct)
    {
        if (token.RevokedReason != RefreshTokenRevocationReason.Rotation)
        {
            // Logout: an old client retrying, never an attack, no matter how long ago.
            // ReuseDetected: the chain is already dead, nothing left to revoke.
            return;
        }

        var sinceRevoked = now - token.RevokedAt!.Value;
        if (sinceRevoked <= options.ReuseGraceWindow)
        {
            // A benign retry on a weak connection. Revoking the chain here would kill the valid
            // session the winning request just created.
            logger.LogInformation(
                "Token {TokenId} replayed after {Seconds:0.0}s — inside the grace window, ignoring.",
                token.Id, sinceRevoked.TotalSeconds);
            return;
        }

        logger.LogWarning(
            "Token {TokenId} replayed after {Seconds:0.0}s — revoking chain {ChainId}.",
            token.Id, sinceRevoked.TotalSeconds, token.ChainId);

        // Only the chain containing this token. The user's other chains are untouched.
#pragma warning disable RS0030 // RefreshToken is not ICommuneScoped — see the note above
        await dbContext.Set<RefreshToken>()
            .Where(other => other.ChainId == token.ChainId && other.RevokedAt == null)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(other => other.RevokedAt, now)
                    .SetProperty(other => other.RevokedReason, RefreshTokenRevocationReason.ReuseDetected),
                ct);
#pragma warning restore RS0030
    }

    /// <summary>
    /// A web sign-in on a browser that already holds a LIVE web session revokes that session first,
    /// so switching between "remember me" and not always goes through a new chain (Contract section
    /// 2.10.2). Matches — and changes — nothing for an unknown, expired, revoked or mobile token.
    /// </summary>
    private async Task RevokeSupersededWebTokenAsync(string rawToken, DateTime now, CancellationToken ct)
    {
        var hash = RefreshTokenGenerator.Hash(rawToken);

#pragma warning disable RS0030 // RefreshToken is not ICommuneScoped — see the note in LogoutAsync
        var revoked = await dbContext.Set<RefreshToken>()
            .Where(token => token.TokenHash == hash
                            && token.RevokedAt == null
                            && token.ExpiresAt > now
                            && token.ChainAbsoluteExpiry > now)
            .Where(AuthEndpointGroup.Web.Owns())
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(token => token.RevokedAt, now)
                    .SetProperty(token => token.RevokedReason, RefreshTokenRevocationReason.Logout),
                ct);
#pragma warning restore RS0030

        if (revoked > 0)
        {
            logger.LogInformation("Web sign-in replaced a live web session on the same browser; revoked its token.");
        }
    }

    /// <summary>
    /// The chain's absolute ceiling, fixed at sign-in (Contract section 2.10.4): 12 hours for a web
    /// session, the shared 90-day ceiling for the other two kinds.
    /// </summary>
    private DateTime ChainCeiling(RefreshTokenSessionKind kind, DateTime signedInAt)
        => kind == RefreshTokenSessionKind.WebSession
            ? signedInAt.Add(webOptions.SessionLifetime)
            : signedInAt.AddDays(options.RefreshAbsoluteDays);

    private async Task<(RefreshToken Entity, string RawToken)> IssueRefreshTokenAsync(
        string userId,
        Guid chainId,
        DateTime chainAbsoluteExpiry,
        RefreshTokenSessionKind kind,
        DateTime now,
        CancellationToken ct)
    {
        var raw = RefreshTokenGenerator.CreateRawToken();

        // Slides forward but never past the chain's absolute ceiling. A web session has no sliding
        // part: every token in its chain expires with the chain, 12 hours after sign-in.
        var sliding = kind switch
        {
            RefreshTokenSessionKind.Mobile => now.AddDays(options.RefreshSlidingDays),
            RefreshTokenSessionKind.WebPersistent => now.AddDays(webOptions.PersistentSlidingDays),
            RefreshTokenSessionKind.WebSession => chainAbsoluteExpiry,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown session kind."),
        };
        var expiresAt = sliding < chainAbsoluteExpiry ? sliding : chainAbsoluteExpiry;

        var entity = new RefreshToken
        {
            UserId = userId,
            ChainId = chainId,
            ChainAbsoluteExpiry = chainAbsoluteExpiry,
            SessionKind = kind,
            TokenHash = RefreshTokenGenerator.Hash(raw),
            ExpiresAt = expiresAt,
            CreatedAt = now,
        };

        await dbContext.Set<RefreshToken>().AddAsync(entity, ct);
        return (entity, raw);
    }

    /// <summary>
    /// The communes an account may reach: <c>["*"]</c> for an administrator, otherwise its assignments.
    /// </summary>
    /// <remarks>
    /// ONE implementation, shared by the token issuer and by <see cref="FindCurrentUserAsync"/>. Two
    /// copies would let <c>GET /auth/me</c> and the <c>commune_ids</c> claim disagree about the same
    /// account, and the front end has no way to tell which one is lying.
    /// </remarks>
    private async Task<IReadOnlyList<string>> CommuneIdsForAsync(AppUser user, CancellationToken ct)
        => AuthClaims.CommuneIdsFor(
            user.HasSystemWideScope,
            user.HasSystemWideScope
                ? []
                : await dbContext.Set<AppUserCommune>()
                    .Where(assignment => assignment.UserId == user.UserId)
                    .Select(assignment => assignment.CommuneId)
                    .ToArrayAsync(ct));

    private async Task<AuthTokens> BuildTokensAsync(
        AppUser user, RefreshToken refresh, string rawRefreshToken, CancellationToken ct)
    {
        var access = accessTokenIssuer.Issue(user, await CommuneIdsForAsync(user, ct));
        return new AuthTokens(
            access.Token, rawRefreshToken, access.ExpiresInSeconds, refresh.ExpiresAt, refresh.SessionKind);
    }
}
