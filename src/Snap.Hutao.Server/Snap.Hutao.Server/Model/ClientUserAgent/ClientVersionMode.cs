// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.ClientUserAgent;

[JsonConverter(typeof(JsonStringEnumConverter<ClientVersionMode>))]
public enum ClientVersionMode
{
    Any,
    GreaterThan,
    Range,
}
