// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

[JsonConverter(typeof(JsonStringEnumConverter<AbyssDeleteScope>))]
public enum AbyssDeleteScope
{
    Schedule = 1,
    Kind = 2,
    Archive = 3,
}
