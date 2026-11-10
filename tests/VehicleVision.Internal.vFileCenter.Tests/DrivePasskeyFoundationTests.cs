// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0
using System.Data;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;
using Xunit;
namespace VehicleVision.Internal.vFileCenter.Tests;

public sealed class DrivePasskeyFoundationTests
{
    [Fact]
    public void DisabledIsFailClosedAndOriginIsConfiguredRatherThanTakenFromTheRequest()
    {
        var context = new DefaultHttpContext(); context.Request.Scheme = "https"; context.Request.Host = new HostString("filecenter.example.invalid");
        Assert.False(new DrivePasskeySettings().AllowsRequest(context));
        var settings = new DrivePasskeySettings { Enabled = true, Origin = "https://filecenter.example.invalid", RpId = "filecenter.example.invalid" }; settings.Validate();
        Assert.True(settings.AllowsRequest(context));
        context.Request.Host = new HostString("evil.example.invalid"); context.Request.Headers["X-Forwarded-Host"] = "filecenter.example.invalid";
        Assert.False(settings.AllowsRequest(context));
    }
    [Theory]
    [InlineData("http://filecenter.example.invalid", "filecenter.example.invalid")]
    [InlineData("https://filecenter.example.invalid/", "filecenter.example.invalid")]
    [InlineData("https://filecenter.example.invalid/path", "filecenter.example.invalid")]
    [InlineData("https://filecenter.example.invalid", "example.invalid")]
    public void InvalidOrBroadOriginRpConfigurationIsRejected(string origin, string rp) => Assert.Throws<InvalidOperationException>(() => new DrivePasskeySettings { Enabled = true, Origin = origin, RpId = rp }.Validate());

    [Fact]
    public async Task CeremonyIsAtomicBoundToSessionPurposeAndStampAndNotReplayed()
    {
        await using var fixture = new DriveTestFixture(); var clock = new CeremonyClock(); var store = Ceremonies(fixture, clock);
        var binding = new DrivePasskeyBinding("user", "session", "browser", "stamp");
        var token = await store.IssueAsync("registration", binding, "private-native-state", TimeSpan.FromMinutes(2));
        Assert.Null(await store.ConsumeAsync(token, "login", binding));
        Assert.Null(await store.ConsumeAsync(token, "registration", binding with { UserId = "other" }));
        Assert.Null(await store.ConsumeAsync(token, "registration", binding with { SessionHash = "other" }));
        Assert.Null(await store.ConsumeAsync(token, "registration", binding with { BrowserHash = "other" }));
        Assert.Null(await store.ConsumeAsync(token, "registration", binding with { StampHash = "other" }));
        var results = await Task.WhenAll(store.ConsumeAsync(token, "registration", binding), store.ConsumeAsync(token, "registration", binding));
        Assert.Single(results.Where(x => x is not null));
        Assert.Equal("private-native-state", results.Single(x => x is not null)!.State);
        Assert.Null(await store.ConsumeAsync(token, "registration", binding));
    }
    [Fact]
    public async Task CeremonyExpiryFutureTimeAndInvalidProtectionFailClosed()
    {
        await using var fixture = new DriveTestFixture(); var clock = new CeremonyClock(); var store = Ceremonies(fixture, clock); var binding = new DrivePasskeyBinding("user", "session", "browser", "stamp");
        var token = await store.IssueAsync("registration", binding, "state", TimeSpan.FromMinutes(2));
        clock.Advance(TimeSpan.FromMinutes(2)); Assert.Null(await store.ConsumeAsync(token, "registration", binding));
        token = await store.IssueAsync("registration", binding, "state", TimeSpan.FromMinutes(2));
        clock.Advance(TimeSpan.FromSeconds(-1)); Assert.Null(await store.ConsumeAsync(token, "registration", binding)); clock.Advance(TimeSpan.FromSeconds(1));
        var row = await fixture.Db.PasskeyCeremonies.SingleAsync(x => x.Id == DrivePasskeyCeremonies.Hash(token)); row.ProtectedState = "invalid"; await fixture.Db.SaveChangesAsync();
        Assert.Null(await store.ConsumeAsync(token, "registration", binding));
        Assert.False(await fixture.Db.PasskeyCeremonies.AsNoTracking().AnyAsync(x => x.Id == row.Id));
    }
    [Fact]
    public async Task NativeCredentialStorageCannotOverwriteAnotherOwnerOrResurrectAfterDeletion()
    {
        await using var fixture = new DriveTestFixture(); var owner = await fixture.User("owner"); var other = await fixture.User("other"); var writes = new DrivePasskeyWriteScope();
        using var store = new DrivePasskeyUserStore(fixture.Db, new IdentityErrorDescriber(), writes);
        var info = new UserPasskeyInfo(new byte[32], [1, 2], DateTimeOffset.UtcNow, 0, null, true, false, false, [], []);
        await Assert.ThrowsAsync<InvalidOperationException>(() => store.AddOrUpdatePasskeyAsync(owner, info, default));
        await using (var tx = await fixture.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        { using (writes.Enter(DrivePasskeyWriteKind.Create)) await store.AddOrUpdatePasskeyAsync(owner, info, default); await tx.CommitAsync(); }
        await using (var tx = await fixture.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        {
            using (writes.Enter(DrivePasskeyWriteKind.Update)) await Assert.ThrowsAsync<InvalidOperationException>(() => store.AddOrUpdatePasskeyAsync(other, info, default));
            using (writes.Enter(DrivePasskeyWriteKind.Create)) await Assert.ThrowsAsync<InvalidOperationException>(() => store.AddOrUpdatePasskeyAsync(owner, info, default));
            using (writes.Enter(DrivePasskeyWriteKind.Remove)) await Assert.ThrowsAsync<InvalidOperationException>(() => store.RemovePasskeyAsync(other, info.CredentialId, default));
            await tx.RollbackAsync();
        }
        await using (var tx = await fixture.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        { using (writes.Enter(DrivePasskeyWriteKind.Remove)) await store.RemovePasskeyAsync(owner, info.CredentialId, default); await tx.CommitAsync(); }
        await using (var tx = await fixture.Db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
        { using (writes.Enter(DrivePasskeyWriteKind.Update)) await Assert.ThrowsAsync<InvalidOperationException>(() => store.AddOrUpdatePasskeyAsync(owner, info, default)); await tx.RollbackAsync(); }
        Assert.Empty(await fixture.Db.UserPasskeys.ToListAsync());
    }
    [Fact]
    public async Task ExistingIdentityColumnShapesAreNotNarrowedByVersionThree()
    {
        await using var fixture = new DriveTestFixture();
        await using var legacy = new LegacyIdentity(new DbContextOptionsBuilder<LegacyIdentity>().UseSqlite("Data Source=:memory:").Options);
        foreach (var oldEntity in legacy.Model.GetEntityTypes())
        {
            var current = fixture.Db.Model.FindEntityType(oldEntity.ClrType); Assert.NotNull(current);
            foreach (var oldProperty in oldEntity.GetProperties())
            {
                var property = current!.FindProperty(oldProperty.Name); Assert.NotNull(property);
                Assert.Equal(oldProperty.GetMaxLength(), property!.GetMaxLength()); Assert.Equal(oldProperty.IsNullable, property.IsNullable); Assert.Equal(oldProperty.GetColumnType(), property.GetColumnType());
            }
        }
        var passkey = fixture.Db.Model.FindEntityType(typeof(IdentityUserPasskey<string>)); Assert.NotNull(passkey);
        Assert.Equal(false, passkey!.FindPrimaryKey()!.FindAnnotation("SqlServer:Clustered")!.Value);
    }
    [Fact]
    public void LogicalAuthenticationSessionRotatesOnNewLoginButRefreshPreservesOnlyValidatedNonce()
    {
        var current = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([], "test"));
        DrivePasskeySessions.New(current); var first = DrivePasskeySessions.Get(current); Assert.NotNull(first);
        var refreshed = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([], "test"));
        DrivePasskeySessions.Refresh(current, refreshed); Assert.Equal(first, DrivePasskeySessions.Get(refreshed));
        DrivePasskeySessions.New(current); Assert.NotEqual(first, DrivePasskeySessions.Get(current));
        var forged = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity([new System.Security.Claims.Claim(DrivePasskeySessions.ClaimType, first!, System.Security.Claims.ClaimValueTypes.String, "external-idp")], "test"));
        Assert.Null(DrivePasskeySessions.Get(forged)); DrivePasskeySessions.Refresh(forged, refreshed); Assert.Null(DrivePasskeySessions.Get(refreshed));
    }    private sealed class LegacyIdentity(DbContextOptions<LegacyIdentity> options) : IdentityDbContext<DriveUser>(options)
    {
        protected override Version SchemaVersion => IdentitySchemaVersions.Version1;
        protected override void OnModelCreating(ModelBuilder model) { base.OnModelCreating(model); model.Ignore<IdentityUserPasskey<string>>(); model.Entity<DriveUser>().Property(x => x.Id).HasMaxLength(128); model.Entity<DriveUser>().Property(x => x.SamlSubject).HasMaxLength(1024); }
    }
    private sealed class CeremonyClock : TimeProvider { private DateTimeOffset now = DateTimeOffset.UtcNow; public override DateTimeOffset GetUtcNow() => now; public void Advance(TimeSpan value) => now += value; }
    private static DrivePasskeyCeremonies Ceremonies(DriveTestFixture fixture, TimeProvider clock) => new(new TestDbFactory(fixture.Options), DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(fixture.Root, "passkey-keys"))), clock);
}


