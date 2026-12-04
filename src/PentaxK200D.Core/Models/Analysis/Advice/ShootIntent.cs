namespace PentaxK200D.Core.Models.Analysis;

/// <summary>
/// docs/rules-integration-plan.md §8.4, stage R6: what the photographer means this shoot to look like, set by hand for the session
/// (<c>session.json</c>, <c>options.intent</c>). A rule-pack rule that declares the tag in <c>excludeIntents</c> stays silent on
/// such a shoot. Never inferred from EXIF or pixels; a preset never sets it. The names are the ones a pack may declare
/// (<c>RulePackValidator.KnownIntents</c>).
/// </summary>
public enum ShootIntent
{
    LowKey,
    HighKey,
    Silhouette,
    IntentionalBlur,
    ShallowDofArt,
    CopyStand,
    NightSky
}
