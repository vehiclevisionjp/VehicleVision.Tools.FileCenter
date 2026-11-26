// Copyright (c) 2026 PMC Co., Ltd. IT Solution Div.
// SPDX-License-Identifier: Apache-2.0

using System;
using System.Collections.Generic;
using VehicleVision.Internal.vFileCenter.Data;
using VehicleVision.Internal.vFileCenter.Services;

namespace VehicleVision.Internal.vFileCenter.Models;

public sealed record DriveSiteListModel(IReadOnlyList<DriveSite> Sites);
public sealed record DriveManagedUrl(Guid Id, string Kind, string Label, string Url, DateTime CreatedUtc);
public sealed record DriveBreadcrumb(Guid? Id, string Name);
public sealed record DriveFolderModel(Guid Id, string Name);
public sealed record DriveExplorerModel(DriveSite Site, Guid? ParentId, IReadOnlyList<DriveNode> Nodes, IReadOnlyList<DriveBreadcrumb> Breadcrumbs, IReadOnlyList<DriveFolderModel> Folders, DrivePermission Permission, string Query, bool Trash, UploadResult? LegacyResult, DriveSharingModel? Sharing, int TrashRetentionDays, IReadOnlyDictionary<Guid, DriveTrashDates>? TrashDates);
public sealed record DriveShareRow(Guid Id, string Target, DrivePermission Permission);
public sealed record DriveSharingModel(DriveSite Site, IReadOnlyList<DriveShareRow> Grants, IReadOnlyList<DriveUser> Users, IReadOnlyList<DriveGroup> Groups, string? GuestUrl, UploadResult? LegacyResult, DrivePermission? EveryonePermission, Guid? ParentId, string? Query);
public sealed record DriveGuestModel(DriveSite Site, string Token, bool Complete = false, int UploadedCount = 0);
public sealed record DriveUserAdministrationModel(IReadOnlyList<DriveUser> Users, IReadOnlyDictionary<string, bool> Administrators, IReadOnlyDictionary<string, string> SamlSubjects, DriveAuthSettings Settings);
public sealed record DriveGroupAdministrationModel(IReadOnlyList<DriveGroup> Groups, IReadOnlyList<DriveUser> Users, IReadOnlyList<DriveGroupMember> Members);
