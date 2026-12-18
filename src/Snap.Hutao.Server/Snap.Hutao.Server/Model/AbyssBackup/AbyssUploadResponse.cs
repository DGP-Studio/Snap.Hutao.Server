// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public sealed record AbyssUploadResponse
{
    public required List<AbyssUploadResult> Items { get; init; }

    public int Created { get => Items.Count(i => i.Status == "Created"); }

    public int Updated { get => Items.Count(i => i.Status == "Updated"); }

    public int Unchanged { get => Items.Count(i => i.Status == "Unchanged"); }

    public int Conflicts { get => Items.Count(i => i.Status == "Conflict"); }
}
