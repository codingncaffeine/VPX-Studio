using System.Text.RegularExpressions;
using VpxStudio.Core.Firmware;

namespace VpxStudio.Core.Play;

/// <summary>Picks what a player wants to hear about from all that a machine counts, which is mostly for its operator.</summary>
public static partial class PlayCounters
{
    /// <summary>What the player did, in plain words and in the machine's own order.</summary>
    public static IReadOnlyList<(string Name, long Count)> Feats(PlayResult result) => result.Counted
        .Select(counted => (Group: counted.Key[..counted.Key.IndexOf('/', StringComparison.Ordinal)], Label: counted.Key[(counted.Key.IndexOf('/', StringComparison.Ordinal) + 1)..], counted.Value))
        .Where(counted => !OperatorGroup().IsMatch(counted.Group) && !OperatorLabel().IsMatch(counted.Label))
        .Select(counted => (SettingWords.Spell(counted.Label), counted.Value))
        .ToList();

    [GeneratedRegex("earning|histogram|stamp", RegexOptions.IgnoreCase)]
    private static partial Regex OperatorGroup();

    [GeneratedRegex(@"coin|slot\b|chute|cred|minute|\bmin\b|time|\bscore|reset|burn|games started|total (plays|free)|balls? played|play(e)?r\.? games|drain|outlane|flipper|h\.?s\.?t\.?d|h\.s\.|hgtd|highest|percentage|replay|tilt|check|checksum|cleared|match|ticket|printout|service|lost ball|ball search|average|avg|meter|percent|buy-?in|attract|proprietary|tournament|failure|regular|novice|\breg game|hi-?score|games? \d player|total games|^balls total|balls saved|\d.*(million|billion)( plus)?$|\d\+ mil\b", RegexOptions.IgnoreCase)]
    private static partial Regex OperatorLabel();
}
