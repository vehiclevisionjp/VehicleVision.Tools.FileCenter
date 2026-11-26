// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace VehicleVision.Internal.vFileCenter.Data;

public sealed class DriveUser : IdentityUser
{
    public string DisplayName { get; set; } = "";
    public bool IsDisabled { get; set; }
    public bool RequireTotp { get; set; }
    public string SamlSubject { get; set; } = "";
}

public sealed class DriveGroup
{
    public static readonly Guid EveryoneId = new("c13efe13-932c-43cc-a720-74ca7d7574ad");
    // The slash keeps this name outside the names accepted by user-managed groups.
    internal const string EveryoneName = "vFileCenter/system/everyone";

    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
}

public sealed class DriveGroupMember
{
    public Guid GroupId { get; set; }
    public string UserId { get; set; } = "";
}

public enum DrivePermission { None = 0, Read = 1, Edit = 2, Manage = 3 }

public sealed class DriveSite
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string OwnerId { get; set; } = "";
    // Existing databases retain this column for compatibility with earlier releases.
    public bool AllowFolderCreation { get; set; } = true;
    public bool IsDeleted { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public string? GuestTokenHash { get; set; }
    public string? ProtectedGuestToken { get; set; }
    public DateTime? GuestExpiresUtc { get; set; }
    public string? ProtectedLegacyGuestResult { get; set; }
    public string? LegacyInboxId { get; set; }
}

public sealed class DriveGrant
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SiteId { get; set; }
    public string? UserId { get; set; }
    public Guid? GroupId { get; set; }
    public DrivePermission Permission { get; set; }
}

public sealed class DriveNode
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid SiteId { get; set; }
    public Guid? ParentId { get; set; }
    public string Name { get; set; } = "";
    public bool IsFolder { get; set; }
    public bool IsDeleted { get; set; }
    public long Length { get; set; }
    public string UploaderId { get; set; } = "";
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class DriveSamlRequestState
{
    public string Id { get; set; } = "";
    public string StateJson { get; set; } = "";
    public DateTime ExpiresUtc { get; set; }
}

public sealed class DriveSamlReplay
{
    public string Id { get; set; } = "";
    public DateTime ExpiresUtc { get; set; }
}

public sealed class DriveConfiguration
{
    public string Id { get; set; } = "";
    public string ValueJson { get; set; } = "";
}

public sealed class DriveImportJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string CreatorId { get; set; } = "";
    public string ProtectedPlan { get; set; } = "";
    public DateTime ExpiresUtc { get; set; }
    public DateTime? AppliedUtc { get; set; }
}

public sealed class DriveDbContext(DbContextOptions<DriveDbContext> options)
    : IdentityDbContext<DriveUser>(options), IDataProtectionKeyContext
{
    protected override Version SchemaVersion => IdentitySchemaVersions.Version3;
    public DbSet<DriveTicketRevocation> TicketRevocations => Set<DriveTicketRevocation>();
    public DbSet<DrivePasskeyCeremony> PasskeyCeremonies => Set<DrivePasskeyCeremony>();
    public DbSet<DriveSite> Sites => Set<DriveSite>();
    public DbSet<DriveNode> Nodes => Set<DriveNode>();
    public DbSet<DriveGroup> Groups => Set<DriveGroup>();
    public DbSet<DriveGroupMember> GroupMembers => Set<DriveGroupMember>();
    public DbSet<DriveGrant> Grants => Set<DriveGrant>();
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
    public DbSet<DriveSamlRequestState> SamlRequests => Set<DriveSamlRequestState>();
    public DbSet<DriveSamlReplay> SamlReplays => Set<DriveSamlReplay>();
    public DbSet<DriveConfiguration> Configuration => Set<DriveConfiguration>();
    public DbSet<DriveImportJob> ImportJobs => Set<DriveImportJob>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<DriveTicketRevocation>(entity => { entity.HasKey(x => x.Id); entity.Property(x => x.Id).HasMaxLength(64); });
        // Keep the existing v1 Identity column shapes. v3 adds passkeys, but must not
        // narrow existing phone numbers or login/token key columns during adoption.
        builder.Entity<DriveUser>().Property(x => x.PhoneNumber).Metadata.SetMaxLength(null);
        builder.Entity<IdentityUserLogin<string>>().Property(x => x.LoginProvider).Metadata.SetMaxLength(null);
        builder.Entity<IdentityUserLogin<string>>().Property(x => x.ProviderKey).Metadata.SetMaxLength(null);
        builder.Entity<IdentityUserToken<string>>().Property(x => x.LoginProvider).Metadata.SetMaxLength(null);
        builder.Entity<IdentityUserToken<string>>().Property(x => x.Name).Metadata.SetMaxLength(null);
        // SQL Server's clustered key limit is smaller than a WebAuthn credential ID.
        builder.Entity<IdentityUserPasskey<string>>(entity => { entity.ToTable("AspNetUserPasskeys"); entity.HasKey(x => x.CredentialId).IsClustered(false); entity.Property(x => x.CredentialId).HasMaxLength(1024); entity.OwnsOne(x => x.Data).ToJson(); entity.HasOne<DriveUser>().WithMany().HasForeignKey(x => x.UserId).IsRequired(); });
        builder.Entity<DrivePasskeyCeremony>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Id).HasMaxLength(64);
            entity.Property(x => x.Purpose).HasMaxLength(32);
            entity.Property(x => x.UserId).HasMaxLength(128);
            entity.Property(x => x.SessionHash).HasMaxLength(64);
            entity.Property(x => x.BrowserHash).HasMaxLength(64);
            entity.Property(x => x.StampHash).HasMaxLength(64);
            entity.Property(x => x.CredentialHash).HasMaxLength(64);
            entity.HasIndex(x => x.ExpiresUtc);
        });
        builder.Entity<DriveUser>().Property(x => x.Id).HasMaxLength(128);
        builder.Entity<DriveUser>().Property(x => x.SamlSubject).HasMaxLength(1024);
        builder.Entity<DriveConfiguration>().Property(x => x.Id).HasMaxLength(64);
        builder.Entity<DriveSamlRequestState>().Property(x => x.Id).HasMaxLength(64);
        builder.Entity<DriveSamlReplay>().Property(x => x.Id).HasMaxLength(64);
        builder.Entity<DriveSamlRequestState>().HasIndex(x => x.ExpiresUtc);
        builder.Entity<DriveSamlReplay>().HasIndex(x => x.ExpiresUtc);
        builder.Entity<DriveGroup>().Property(x => x.Name).HasMaxLength(200);
        builder.Entity<DriveSite>().Property(x => x.Name).HasMaxLength(200);
        builder.Entity<DriveSite>().HasIndex(x => x.LegacyInboxId).IsUnique();
        builder.Entity<DriveSite>().HasOne<DriveUser>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<DriveNode>().Property(x => x.Name).HasMaxLength(255);
        builder.Entity<DriveNode>().HasOne<DriveSite>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Restrict);
        builder.Entity<DriveNode>().HasAlternateKey(x => new { x.Id, x.SiteId });
        builder.Entity<DriveNode>().HasOne<DriveNode>().WithMany()
            .HasForeignKey(x => new { x.ParentId, x.SiteId }).HasPrincipalKey(x => new { x.Id, x.SiteId }).OnDelete(DeleteBehavior.Restrict);
        // Names deliberately aren't unique: every item is addressed by its GUID.
        builder.Entity<DriveNode>().HasIndex(x => new { x.SiteId, x.ParentId });
        builder.Entity<DriveGroup>().HasIndex(x => x.Name).IsUnique();
        builder.Entity<DriveGroupMember>().HasKey(x => new { x.GroupId, x.UserId });
        builder.Entity<DriveGroupMember>().HasOne<DriveGroup>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<DriveGroupMember>().HasOne<DriveUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<DriveGrant>().HasOne<DriveSite>().WithMany().HasForeignKey(x => x.SiteId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<DriveGrant>().HasOne<DriveUser>().WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<DriveGrant>().HasOne<DriveGroup>().WithMany().HasForeignKey(x => x.GroupId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<DriveGrant>().HasIndex(x => new { x.SiteId, x.UserId }).IsUnique();
        builder.Entity<DriveGrant>().HasIndex(x => new { x.SiteId, x.GroupId }).IsUnique();
        builder.Entity<DriveGrant>().ToTable(t => t.HasCheckConstraint("GrantTarget", "(UserId IS NOT NULL AND GroupId IS NULL) OR (UserId IS NULL AND GroupId IS NOT NULL)"));
    }
}
