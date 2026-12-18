// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

#if HUTAO_CLIENT_SOURCE
// Client source generation supplies numeric identity wrappers and resource names in the Windows app.
global using System.Diagnostics.CodeAnalysis;
global using AvatarId = System.UInt32;
global using HardChallengeScheduleId = System.UInt32;
global using Level = System.UInt32;
global using MonsterId = System.UInt32;
global using RoleCombatScheduleId = System.UInt32;

namespace Snap.Hutao.Model.Primitive { }

internal static partial class SH
{
    public const string ModelIntrinsicItemQualityWhite = nameof(ModelIntrinsicItemQualityWhite);
    public const string ModelIntrinsicItemQualityGreen = nameof(ModelIntrinsicItemQualityGreen);
    public const string ModelIntrinsicItemQualityBlue = nameof(ModelIntrinsicItemQualityBlue);
    public const string ModelIntrinsicItemQualityPurple = nameof(ModelIntrinsicItemQualityPurple);
    public const string ModelIntrinsicItemQualityOrange = nameof(ModelIntrinsicItemQualityOrange);
    public const string ModelIntrinsicItemQualityRed = nameof(ModelIntrinsicItemQualityRed);
    public const string ModelIntrinsicHardChallengeDifficultyLevelNormal = nameof(ModelIntrinsicHardChallengeDifficultyLevelNormal);
    public const string ModelIntrinsicHardChallengeDifficultyLevelAdvancing = nameof(ModelIntrinsicHardChallengeDifficultyLevelAdvancing);
    public const string ModelIntrinsicHardChallengeDifficultyLevelHard = nameof(ModelIntrinsicHardChallengeDifficultyLevelHard);
    public const string ModelIntrinsicHardChallengeDifficultyLevelMenacing = nameof(ModelIntrinsicHardChallengeDifficultyLevelMenacing);
    public const string ModelIntrinsicHardChallengeDifficultyLevelFearless = nameof(ModelIntrinsicHardChallengeDifficultyLevelFearless);
    public const string ModelIntrinsicHardChallengeDifficultyLevelDire = nameof(ModelIntrinsicHardChallengeDifficultyLevelDire);
    public const string ModelIntrinsicRoleCombatDifficultyLevelEasy = nameof(ModelIntrinsicRoleCombatDifficultyLevelEasy);
    public const string ModelIntrinsicRoleCombatDifficultyLevelNormal = nameof(ModelIntrinsicRoleCombatDifficultyLevelNormal);
    public const string ModelIntrinsicRoleCombatDifficultyLevelHard = nameof(ModelIntrinsicRoleCombatDifficultyLevelHard);
    public const string ModelIntrinsicRoleCombatDifficultyLevelVisionary = nameof(ModelIntrinsicRoleCombatDifficultyLevelVisionary);
    public const string ModelIntrinsicRoleCombatDifficultyLevelLunar = nameof(ModelIntrinsicRoleCombatDifficultyLevelLunar);
    public const string WebHardChallengeBestAvatarTypeOneAttack = nameof(WebHardChallengeBestAvatarTypeOneAttack);
    public const string WebHardChallengeBestAvatarTypeAllAttack = nameof(WebHardChallengeBestAvatarTypeAllAttack);
}
#endif
