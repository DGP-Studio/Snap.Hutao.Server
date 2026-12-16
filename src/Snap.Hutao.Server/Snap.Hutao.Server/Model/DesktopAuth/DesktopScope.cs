// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.DesktopAuth;

[Flags]
public enum DesktopScope
{
    Identity = 1,
    GachaRead = 2,
    GachaUpload = 4,
    GachaDelete = 8,
    Profile = 16,
}
