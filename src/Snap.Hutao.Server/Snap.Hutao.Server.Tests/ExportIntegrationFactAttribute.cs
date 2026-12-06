// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class ExportIntegrationFactAttribute : FactAttribute
{
    public ExportIntegrationFactAttribute(params string[] variables)
    {
        string[] missing = variables.Where(variable => string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(variable))).ToArray();
        if (missing.Length > 0)
        {
            Skip = $"Set {string.Join(", ", missing)} to isolated test services to run this integration test.";
        }
    }
}
