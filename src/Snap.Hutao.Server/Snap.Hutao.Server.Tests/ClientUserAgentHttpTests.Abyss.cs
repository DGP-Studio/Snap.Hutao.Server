// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Snap.Hutao.Server.Model.AbyssBackup;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.Authorization;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed partial class ClientUserAgentHttpTests
{
    [Fact]
    public async Task AbyssBackupHttpUsesBearerAndIndependentUaRules()
    {
        const string Uid = "100000001";
        using ExportTestEnvironment environment = new();
        await using WebApplication app = await CreateServerAsync(environment);
        using HttpClient client = app.GetTestClient();
        JsonElement spec = await client.GetFromJsonAsync<JsonElement>("/swagger/AbyssBackup/swagger.json");
        Assert.Equal(5, spec.GetProperty("paths").EnumerateObject().Count());
        Assert.True(spec.GetProperty("paths").GetProperty("/AbyssBackup/Upload").GetProperty("post").TryGetProperty("description", out _));
        using HttpResponseMessage anonymous = await client.GetAsync("/AbyssBackup/Entries");
        Assert.True(anonymous.Headers.CacheControl?.NoStore);
        Assert.Equal(ReturnCode.LoginFail, await ReadCodeAsync(anonymous));
        client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            claims: [new Claim(PassportClaimTypes.UserId, "1")], expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new(SigningKey, SecurityAlgorithms.HmacSha256))));
        AbyssUploadItem item = AbyssBackupTests.Spiral(42);
        AbyssUpload upload = new() { Uid = Uid, Items = [item] };
        using HttpResponseMessage expired = await client.PostAsJsonAsync("/AbyssBackup/Upload", upload);
        Assert.Equal(ReturnCode.GachaLogServiceNotAllowed, await ReadCodeAsync(expired));
        await environment.Context.Users.Where(u => u.Id == 1).ExecuteUpdateAsync(s => s.SetProperty(u => u.IsLicensedDeveloper, true));
        using HttpResponseMessage malformed = await client.PostAsJsonAsync("/AbyssBackup/Upload", new { Uid });
        Assert.True(malformed.Headers.CacheControl?.NoStore);
        Assert.Equal(ReturnCode.InvalidAbyssBackup, await ReadCodeAsync(malformed));
        string invalidName = JsonSerializer.Serialize(upload).Replace("\"next\"", "\"\\uD800\"");
        using HttpResponseMessage invalidUnicode = await client.PostAsync("/AbyssBackup/Upload",
            new StringContent(invalidName, System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, invalidUnicode.StatusCode);
        Assert.Equal(ReturnCode.InvalidAbyssBackup, await ReadCodeAsync(invalidUnicode));
        using HttpResponseMessage added = await client.PostAsJsonAsync("/AbyssBackup/Upload", upload);
        Assert.Equal(ReturnCode.Success, await ReadCodeAsync(added));
        JsonElement manifest = (await client.GetFromJsonAsync<JsonElement>($"/AbyssBackup/Manifest?uid={Uid}")).GetProperty("data");
        Guid revision = manifest.GetProperty("Items")[0].GetProperty("Revision").GetGuid();
        using HttpResponseMessage result = await client.PostAsJsonAsync("/AbyssBackup/Retrieve", new { Uid, Items = new[] { new { Kind = 1, ScheduleId = 42 } } });
        Assert.True(result.Headers.CacheControl?.NoStore);
        Assert.Equal(42, (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data")[0].GetProperty("Payload").GetProperty("schedule_id").GetInt32());
        var deletion = new { Uid, Scope = "Schedule", Kind = 1, ScheduleId = 42, ExpectedRevision = Guid.NewGuid() };
        using HttpResponseMessage stale = await client.PostAsJsonAsync("/AbyssBackup/Delete", deletion);
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        using HttpResponseMessage removed = await client.PostAsJsonAsync("/AbyssBackup/Delete", deletion with { ExpectedRevision = revision });
        Assert.Equal(ReturnCode.Success, await ReadCodeAsync(removed));
        using HttpResponseMessage retry = await client.PostAsJsonAsync("/AbyssBackup/Upload", upload);
        JsonElement conflict = (await retry.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("Items")[0];
        Assert.Equal("Conflict", conflict.GetProperty("Status").GetString());
        Assert.Equal("CreateRevisionChanged", conflict.GetProperty("Reason").GetString());
        Guid create = (await client.GetFromJsonAsync<JsonElement>("/AbyssBackup/Entries")).GetProperty("data").GetProperty("CreateRevision").GetGuid();
        using HttpResponseMessage fresh = await client.PostAsJsonAsync("/AbyssBackup/Upload", upload with { CreateRevision = create });
        Assert.Equal(1, (await fresh.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data").GetProperty("Created").GetInt32());

        using AdminSession admin = await SignInMaintainerAsync(app);
        JsonElement policy = await ReadPolicyAsync(admin);
        Assert.Equal(5, policy.GetProperty("endpoints").EnumerateArray().Count(e => e.GetProperty("id").GetString()!.Contains("/AbyssBackup/")));
        using HttpResponseMessage enabled = await admin.WriteAsync(HttpMethod.Put, "/endpoints", new
        {
            EndpointId = "GET /AbyssBackup/Entries", Enabled = true, Revision = policy.GetProperty("revision").GetGuid(),
        });
        Assert.Equal(HttpStatusCode.NoContent, enabled.StatusCode);
        using HttpResponseMessage guarded = await client.GetAsync("/AbyssBackup/Entries");
        Assert.Equal(ReturnCode.ClientUserAgentNotAllowed, await ReadCodeAsync(guarded));
        using HttpResponseMessage allowed = await DesktopRequestAsync(client, HttpMethod.Get, "/AbyssBackup/Entries", "Snap Hutao/1.17.1.0");
        Assert.Equal(ReturnCode.Success, await ReadCodeAsync(allowed));
    }
}
