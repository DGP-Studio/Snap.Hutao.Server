// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

// Only replaces client UI metadata, generated constructors, scheduling, and repository IO.
// JSON models, converters, version dispatch, and record import/conversion are linked unchanged.
#if HUTAO_CLIENT_SOURCE
global using System.Text.Json;
global using System.Text.Json.Serialization;
global using Microsoft.Extensions.DependencyInjection;

internal sealed class GeneratedConstructorAttribute : Attribute;
internal sealed class ExtendedEnumAttribute : Attribute;
internal sealed class LocalizationKeyAttribute(string key) : Attribute { public string Key { get; } = key; }
internal sealed class ServiceAttribute(ServiceLifetime lifetime, Type type) : Attribute { public ServiceLifetime Lifetime { get; } = lifetime; public Type Type { get; } = type; }
internal interface ITaskContext { ValueTask SwitchToBackgroundAsync(); }
internal static partial class SH
{
    public const string WebGachaConfigTypeNoviceWish = "novice";
    public const string WebGachaConfigTypePermanentWish = "standard";
    public const string WebGachaConfigTypeAvatarEventWish = "avatar";
    public const string WebGachaConfigTypeWeaponEventWish = "weapon";
    public const string WebGachaConfigTypeAvatarEventWish2 = "avatar2";
    public const string WebGachaConfigTypeChronicledWish = "chronicled";
    public static string FormatServiceUIGFImportInvalidItem(long id) => "Invalid test item";
}

namespace JetBrains.Annotations { internal sealed class UsedImplicitlyAttribute : Attribute; }
namespace Snap.Hutao.UI.Xaml.Data { internal interface ISelectable; }
namespace Snap.Hutao.Core.Database.Abstraction { internal interface IPropertyValuesProvider; }
namespace Snap.Hutao.Core.ExceptionService
{
    internal static class HutaoException { public static Exception Throw(string message) => new InvalidOperationException(message); }
}
namespace Snap.Hutao.Web.Hoyolab.Hk4e.Event.GachaInfo
{
    internal sealed class GachaLogItem { public GachaType GachaType { get; init; } public DateTimeOffset Time { get; init; } public long Id { get; init; } }
    internal static class GachaTypeExtensions { public static GachaType ToQueryType(this GachaType type) => throw new NotSupportedException("The web API acquisition path is not used in this import test."); }
}
namespace Snap.Hutao.Service.GachaLog
{
    internal interface IGachaLogRepository
    {
        Snap.Hutao.Model.Entity.GachaArchive? GetGachaArchiveByUid(string uid);
        void AddGachaArchive(Snap.Hutao.Model.Entity.GachaArchive archive);
        long GetOldestGachaItemIdByArchiveIdAndQueryType(Guid archive, Snap.Hutao.Web.Hoyolab.Hk4e.Event.GachaInfo.GachaType type);
        void AddGachaItemRange(List<Snap.Hutao.Model.Entity.GachaItem> items);
    }
    internal static class GachaLog
    {
        public static Snap.Hutao.Web.Hoyolab.Hk4e.Event.GachaInfo.GachaType[] QueryTypes =>
        [Snap.Hutao.Web.Hoyolab.Hk4e.Event.GachaInfo.GachaType.NewBie, Snap.Hutao.Web.Hoyolab.Hk4e.Event.GachaInfo.GachaType.Standard,
         Snap.Hutao.Web.Hoyolab.Hk4e.Event.GachaInfo.GachaType.ActivityAvatar, Snap.Hutao.Web.Hoyolab.Hk4e.Event.GachaInfo.GachaType.ActivityWeapon,
         Snap.Hutao.Web.Hoyolab.Hk4e.Event.GachaInfo.GachaType.ActivityCity];
    }
}
namespace Snap.Hutao.Service.UIGF
{
    internal sealed partial class UIGFService
    {
        public partial UIGFService(IServiceProvider serviceProvider) { this.serviceProvider = serviceProvider; }
    }
    internal abstract partial class AbstractUIGF40ImportService
    {
        public partial AbstractUIGF40ImportService(IServiceProvider serviceProvider)
        {
            this.serviceProvider = serviceProvider;
            taskContext = serviceProvider.GetRequiredService<ITaskContext>();
        }
    }
}
#endif
