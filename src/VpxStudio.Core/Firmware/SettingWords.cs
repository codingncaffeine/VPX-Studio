using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace VpxStudio.Core.Firmware;

/// <summary>What a setting is about. Settings are shown under these headings, in this order.</summary>
public enum SettingTopic
{
    Basics,
    Credits,
    Awards,
    HighScores,
    Sound,
    Display,
    Rules,
    Hardware,
}

/// <summary>A setting's name in plain words, what it does (null when that isn't known), and what it is about.</summary>
public sealed record SettingText(string Name, string? Explanation, SettingTopic Topic);

/// <summary>
/// Puts the makers' short labels into plain words. The machines' displays had room for a dozen letters, so
/// their menus say things like "Max E.B. Per B.I.P."; here every label is spelled out, and the common ones are
/// explained. A label nothing is known about keeps the maker's words, and says so, rather than being guessed at.
/// </summary>
public static partial class SettingWords
{
    private static readonly (string Pattern, string Name, string Explanation, SettingTopic Topic)[] Common =
    [
        // The ones people come for.
        ("master volume|volume", "Volume", "How loud the machine plays its music, speech and sound effects.", SettingTopic.Basics),
        ("balls? per game|balls/game|number of balls", "Balls per game", "How many balls each player gets in a game.", SettingTopic.Basics),
        ("game rules|game difficulty", "How hard the game is", "How hard the whole game is. It changes many of the game's own rules at once.", SettingTopic.Basics),
        ("free ?play", "Free play", "Play without putting in coins. Pressing Start begins a game right away.", SettingTopic.Basics),
        ("tilt warnings?", "Tilt warnings", "How many times you can shake the machine too hard before it tilts and you lose the ball.", SettingTopic.Basics),
        ("ball sav(e|er) time(r)?|ball saves?( time)?", "Ball saver", "How long after launch the machine gives you the ball back if you lose it.", SettingTopic.Basics),
        ("country", "Country", "Which country's version of the machine this is. It can change the language, the prices and how the game is set up.", SettingTopic.Basics),
        ("language", "Language", "The language the machine shows and speaks.", SettingTopic.Basics),
        ("player language select", "Let players choose the language", "Whether players can pick the machine's language before a game.", SettingTopic.Display),

        // Coins and credits.
        ("game pric(e|ing)|pricing control|coinage( \\(code\\))?", "Price of a game", "How many coins a game costs. The choices are the maker's ready-made price lists for different countries.", SettingTopic.Credits),
        ("left coin chute.*|coin chute #1.*", "Left coin slot", "How many coins in the left slot buy a credit. In Visual Pinball this is usually the slot the 5 key uses.", SettingTopic.Credits),
        ("cent(er|re) coin chute( \\(.*\\))?|coin chute #2.*", "Center coin slot", "How many coins in the center slot buy a credit.", SettingTopic.Credits),
        ("right coin chute.*|coin chute #3.*", "Right coin slot", "How many coins in the right slot buy a credit.", SettingTopic.Credits),
        ("left/right coin chute control|coin chute 1 and 2 control", "Left and right slots priced together", "Whether the right coin slot has its own price or uses the left slot's.", SettingTopic.Credits),
        ("3rd coin chute credits( control)?", "Bonus credits from the third slot", "Whether the third coin slot adds nine extra credits.", SettingTopic.Credits),
        ("left coin slot multiplier|cent(er|re) coin slot multiplier|right coin slot multiplier", "", "How many coin units one coin in this slot is worth.", SettingTopic.Credits),
        ("coin units required for credit|coin units per credit", "Coin units for one credit", "How many coin units buy one credit.", SettingTopic.Credits),
        ("coin units bonus point", "Coin units for a bonus credit", "How many coin units have to go in before the machine adds a bonus credit.", SettingTopic.Credits),
        ("minimum coin units", "Fewest coin units before any credit", "How many coin units have to go in before the machine gives any credit at all.", SettingTopic.Credits),
        ("max(imum)? credits|credits? limit", "Most credits", "The most credits the machine holds. Coins put in after that are not counted.", SettingTopic.Credits),
        ("credits? display(ed)?", "Show credits", "Whether the machine shows how many credits it has.", SettingTopic.Credits),
        ("coin input delay", "Coin input delay", "The short wait between a coin going in and the machine counting it.", SettingTopic.Hardware),
        ("freeplay message", "Free play message", "Whether the display says that the machine is on free play.", SettingTopic.Credits),

        // Replays, extra balls, specials and the match.
        ("replay system|replay type", "How the replay score is set", "Fixed keeps the replay scores where you set them. Automatic moves the score up and down so that the chosen share of games wins one. Dynamic lowers the score a little after every game until somebody reaches it, then raises it again.", SettingTopic.Awards),
        ("auto-percentage control", "Replay score adjusts itself", "Whether the machine moves its replay score by itself to keep to a share of games.", SettingTopic.Awards),
        ("replay/manual|replays: fixed/.*", "Share of games that win a replay", "How often a free game should be won on score. The machine moves its replay score to match. \"Fixed scores\" keeps the replay scores where they are.", SettingTopic.Awards),
        ("replay percent(age)?", "Share of games that win a replay", "How often a free game should be won on score. The machine moves its replay score to match.", SettingTopic.Awards),
        ("replay start|start replay", "First replay score when it adjusts itself", "The replay score the machine starts from when it sets the score by percentage.", SettingTopic.Awards),
        ("auto replay start", "First replay score when it adjusts itself", "The replay score the machine starts from when it sets the score by percentage.", SettingTopic.Awards),
        ("dynamic replay start", "First replay score when it rises with each win", "The replay score the machine starts from in its dynamic mode.", SettingTopic.Awards),
        ("replay levels|levels replay", "Number of replay scores", "How many different scores win a replay in one game.", SettingTopic.Awards),
        ("replay (level|l) ?#?1|replay 1 score|first replay (level|score)", "First replay score", "The first score that wins a replay.", SettingTopic.Awards),
        ("replay (level|l) ?#?2|replay 2 score|second replay (level|score)", "Second replay score", "The second score that wins a replay.", SettingTopic.Awards),
        ("replay (level|l) ?#?3|replay 3 score|third replay (level|score)", "Third replay score", "The third score that wins a replay.", SettingTopic.Awards),
        ("replay (level|l) ?#?4|replay 4 score", "Fourth replay score", "The fourth score that wins a replay.", SettingTopic.Awards),
        ("replay boost", "Raise the replay score after a win", "Whether the replay score goes up each time a player reaches it.", SettingTopic.Awards),
        ("(replay|game) awards?|award replay", "Prize for reaching the replay score", "What a player wins for reaching the replay score.", SettingTopic.Awards),
        ("replay limit|replays per game", "Most replays in a game", "How many free games one player can win in a single game.", SettingTopic.Awards),
        ("free game limit|limit free ?game", "Most free games in a game", "How many free games one player can win in a single game.", SettingTopic.Awards),
        ("special awards?|playfield special|outlane special", "Prize for a special", "What a player wins when the \"special\" light is lit and hit.", SettingTopic.Awards),
        ("special limit|specials per game", "Most specials in a game", "How many specials one player can win in a single game.", SettingTopic.Awards),
        ("special percent(age)?", "Share of games that win a special", "How often a special should be won. The machine makes it easier or harder to match.", SettingTopic.Awards),
        ("extra ball limit|limit ex(tra)? balls|max\\.? extra balls?|max\\.? e\\.b\\. count|extra balls per game", "Most extra balls", "The most extra balls a player can collect.", SettingTopic.Awards),
        ("max\\.? e\\.b\\. per b\\.i\\.p\\.", "Most extra balls won on one ball", "How many extra balls a player can win while a single ball is in play.", SettingTopic.Awards),
        ("extra ?ball perce?nt(age)?|ex\\. ball percent", "Share of games that win an extra ball", "How often an extra ball should be won. The machine makes it easier or harder to match.", SettingTopic.Awards),
        ("extra ?ball memory", "Remember a lit extra ball", "Whether a lit extra ball is still lit on your next ball.", SettingTopic.Awards),
        ("special memory", "Remember a lit special", "Whether a lit special is still lit on your next ball.", SettingTopic.Awards),
        ("buy extra ball", "Price of one more ball", "What it costs to buy one more ball when the game ends, if the game sells them.", SettingTopic.Awards),
        ("buy.?in (type|allowed)", "Buying one more ball", "Whether a player can buy one more ball when the game ends, and what kind.", SettingTopic.Awards),
        ("buy.?in count|extra ball buy.?in count|# eb buy.?in allowed", "Most balls you can buy", "How many extra balls a player can buy in one game.", SettingTopic.Awards),
        ("consolation ball", "Consolation ball", "Whether the machine may light an extra ball on your last ball when the game has gone badly.", SettingTopic.Awards),
        ("match|match feature|match percent(age)?", "Match at the end of a game", "The number draw after a game. If the last digits of your score match, you win a prize. A percentage is how often it should be won.", SettingTopic.Awards),
        ("match award", "Prize for a match", "What a player wins in the number draw at the end of a game.", SettingTopic.Awards),
        ("ex\\. ball ticket", "Ticket for an extra ball", "Whether an extra ball also pays a ticket, on machines with a ticket dispenser.", SettingTopic.Hardware),
        ("novelty( mode)?", "Novelty mode", "Whether extra balls and free games are replaced by points.", SettingTopic.Awards),
        ("default buy-?in hs ?([1-4])", "High score $1 for games with bought balls, after a reset", "Games in which a player bought a ball have a high score list of their own. This is the score that place starts with when it is reset.", SettingTopic.HighScores),
        ("clock start hour", "Hour the game's clock starts at", "Where the clock on the playfield stands when a game begins.", SettingTopic.Rules),
        ("tilt penalty", "What a tilt costs", "Whether a tilt ends the ball or the whole game.", SettingTopic.Rules),
        ("extra ball && special timing", "Time to collect an extra ball or special", "How long a lit extra ball or special stays lit.", SettingTopic.Awards),
        ("bonus ball feature", "Bonus ball", "Whether the game can give a bonus ball.", SettingTopic.Awards),
        ("game mode", "Prize for a replay", "What players win for replays and specials: a free game, an extra ball or tickets, depending on the machine. Novelty gives points instead.", SettingTopic.Awards),
        ("auto[- ]percentaging", "Replay score adjusts itself", "Whether the machine moves its replay scores by itself, so that the share of games that win a free game comes out as you set it.", SettingTopic.Awards),
        ("game percent payout", "Share of games that win a free game", "How often a free game should be won, by score, special, high score or match. The machine only goes by it while its replay score adjusts itself.", SettingTopic.Awards),
        ("match percent payout", "Share of games that win the match", "How often the number draw after a game should win a free game. Zero turns the draw off.", SettingTopic.Awards),
        ("high game replays", "Free games for the best score", "How many free games a player wins for beating the highest score.", SettingTopic.HighScores),
        ("replay level boost", "Raise the replay score after a win", "How much the replay score goes up after a good player wins a replay. It goes back down once the free games have been played. Zero or off leaves it where it is.", SettingTopic.Awards),
        ("last ball special", "Special on the last ball", "Whether a special can light on your last ball when your score is still low.", SettingTopic.Awards),
        ("high [a-z]+ special", "", "Whether beating this record wins a special.", SettingTopic.Awards),
        ("(1 coin|game) buy-in bonus", "Cheaper next game", "Whether players get ten seconds after a game to buy the next one for this many coins.", SettingTopic.Credits),
        ("extended play", "Buying one more ball", "Whether players get ten seconds after their last ball to buy one more, and for how many coins.", SettingTopic.Awards),
        ("extended play maximum", "Most balls you can buy", "How many extra balls a player can buy in one game. With several players, each can buy only one.", SettingTopic.Awards),
        ("extended play chutes?(\\(s\\))?", "Coin slots that buy a ball", "Which coin slots count toward buying one more ball or the cheaper next game. Coins in the others go toward a new game.", SettingTopic.Credits),

        // High scores.
        ("allow high scores|hi ?scores allowed", "Keep high scores", "Whether the machine keeps a list of the best scores.", SettingTopic.HighScores),
        ("high score award|hstd award|high score awards|high game to date awards|high score to date awards?", "Prize for a high score", "What a player wins for getting onto the high score list.", SettingTopic.HighScores),
        ("grand champion awards?", "Credits for the best score", "How many credits a player wins for the best score of all.", SettingTopic.HighScores),
        ("hi(gh )?score #?1 awards?", "Credits for first place", "How many credits a player wins for first place on the high score list.", SettingTopic.HighScores),
        ("hi(gh )?score #?2 awards?", "Credits for second place", "How many credits a player wins for second place on the high score list.", SettingTopic.HighScores),
        ("hi(gh )?score #?3 awards?", "Credits for third place", "How many credits a player wins for third place on the high score list.", SettingTopic.HighScores),
        ("hi(gh )?score #?4 awards?", "Credits for fourth place", "How many credits a player wins for fourth place on the high score list.", SettingTopic.HighScores),
        ("hstd credits|credits for high score", "Credits for a high score", "How many credits a player wins for a high score.", SettingTopic.HighScores),
        ("world record awards", "Credits for beating the record", "How many credits a player wins for the best score the machine has ever seen.", SettingTopic.HighScores),
        ("todays ([1-5]) awards", "Credits for place $1 of the day", "How many credits a player wins for this place on the list of the day's best scores.", SettingTopic.HighScores),
        ("back up todays ([1-5])", "Score of the day $1 after a reset", "The score this place on the list of the day's best scores starts with when it is reset. It does not change the score there now.", SettingTopic.HighScores),
        ("grand champion score|backup world record", "Best score after a reset", "The best score of all that the list starts with when it is reset. It does not change the score there now.", SettingTopic.HighScores),
        ("(backup |default )?hi(gh )?score #?(10|[1-9])", "High score $3 after a reset", "The score this place starts with when high scores are reset. It does not change the scores there now.", SettingTopic.HighScores),
        ("backup hstd", "High score after a reset", "The high score the machine starts with when high scores are reset. It does not change the score there now.", SettingTopic.HighScores),
        ("hstd reset count|reset h\\.?s\\.?t\\.?d\\.? every", "Games until high scores reset", "After this many games the machine puts its high scores back to the starting ones. On machines with a grand champion, that score stays.", SettingTopic.HighScores),
        ("hstd initials|high score initi?als", "Letters in a high score name", "Whether players enter three initials or a longer name.", SettingTopic.HighScores),
        ("high games to date( control)?", "Clear high scores at power-off", "Whether high scores two to five are cleared when the machine is turned off.", SettingTopic.HighScores),

        ("high games 2-5", "High scores two to five at power-off", "Whether the second to fifth best scores are kept or cleared when the machine is turned off. The best score always stays.", SettingTopic.HighScores),

        // Sound.
        ("volume control|background volume", "Background music volume", "How loud the background music is next to everything else.", SettingTopic.Sound),
        ("music volume|bkgrnd music volume", "Music volume", "How loud the music is next to the sound effects.", SettingTopic.Sound),
        ("speech volume", "Speech volume", "How loud the speech is compared with everything else.", SettingTopic.Sound),
        ("music attenuation", "Quieter music", "How much the music is turned down compared with everything else.", SettingTopic.Sound),
        ("speech attenuation", "Quieter speech", "How much the speech is turned down compared with everything else.", SettingTopic.Sound),
        ("knocker volume", "Knocker strength", "How loud the knock is when you win a free game.", SettingTopic.Sound),
        ("(a-?mode|attract|attr\\.?)( mode)? (sounds?|music|snds)", "Sound while nobody is playing", "Whether, or how often, the machine makes itself heard while it waits for a player.", SettingTopic.Sound),
        ("min\\.? vol\\.? override", "Allow the volume to go to zero", "Whether the volume can be turned all the way down.", SettingTopic.Sound),
        ("german speech", "German speech", "Whether the machine speaks German.", SettingTopic.Sound),
        ("instructional speech", "Spoken hints", "Whether the machine tells players out loud what to shoot for.", SettingTopic.Sound),
        ("coin switch tune", "Tune for a coin", "The tune the machine plays when a coin goes in.", SettingTopic.Sound),
        ("replay button tune", "Tune for the Start button", "The tune the machine plays when Start is pressed.", SettingTopic.Sound),
        ("background sound", "Background sound", "Whether a background sound plays during a game.", SettingTopic.Sound),

        // Display.
        ("custom message", "Your own message", "Whether the display shows a message that was typed in through the machine's own menu.", SettingTopic.Display),
        ("attract message( [12])?", "Your own message$1", "Whether the display shows a message that was typed in through the machine's own menu, while nobody is playing.", SettingTopic.Display),
        ("clock style|time format", "Clock", "Whether the time is shown with AM and PM or on a 24-hour clock.", SettingTopic.Display),
        ("date style", "Date", "The order the day, month and year are shown in.", SettingTopic.Display),
        ("show time \\+ date", "Show the time and date", "Whether the display shows the time and date while nobody is playing.", SettingTopic.Display),
        ("euro\\.? scr\\.? format", "European score format", "Whether scores are written with periods instead of commas.", SettingTopic.Display),
        ("allow dim\\.? illum\\.?", "Allow dimmed lights", "Whether the game may dim the playfield's general lighting for effect.", SettingTopic.Display),
        ("general illumination intensity", "Brightness of the playfield lighting", "How bright the playfield's general lighting is.", SettingTopic.Display),
        ("abort animations", "Let players skip animations", "Whether players can cut an animation short, usually with the flipper buttons.", SettingTopic.Display),

        // How a game runs.
        ("game ?re-?start|restart game", "Restart with the Start button", "Whether pressing Start in the middle of a game, after the first ball, ends it and begins a new one.", SettingTopic.Rules),
        ("game inactivity timer", "End an abandoned game", "How many minutes nothing may happen on the playfield before the machine ends the game. Zero lets a game wait forever.", SettingTopic.Rules),
        ("ball time safety", "Ball saver", "How long after launch the machine gives you the ball back if you lose it. The easier the setting, the longer it is, and Very hard turns it off.", SettingTopic.Basics),
        ("reduced scoring", "Lower scoring", "Whether some of the game's big awards score less.", SettingTopic.Rules),
        ("timed plunger", "Launch the ball automatically", "How long the machine waits for you to launch the ball before it does it for you.", SettingTopic.Rules),
        ("flipper plunger|flipper ball launch", "Launch the ball with a flipper button", "Whether a flipper button can launch the ball too.", SettingTopic.Rules),
        ("tournament (mode|style)", "Tournament rules", "Whose tournament rules the machine follows. None is for ordinary play.", SettingTopic.Rules),
        ("novice mode( enabled)?", "Beginner's mode", "Whether the game has an easier mode for beginners.", SettingTopic.Rules),
        ("tournament play|plyr tournament|competition mode", "Tournament play", "Takes the luck out of the game's random parts, so that every player gets the same chances.", SettingTopic.Rules),
        ("player competition|allow player comp\\. mode", "Let players start a competition game", "Whether players can turn the luck off for one game themselves, by holding the left flipper button before pressing Start.", SettingTopic.Rules),
        ("team scores", "Team scores", "In a game with four players, adds up the scores of players one and three against players two and four.", SettingTopic.Rules),
        ("no bonus flips", "Flippers off during the bonus count", "Whether the flippers stop working while the end-of-ball bonus is counted.", SettingTopic.Rules),
        ("family mode|adult (content|speech|language)( enabled)?|modesty feature", "Family-friendly language", "Whether the game's stronger language and content are allowed.", SettingTopic.Rules),
        ("kickback (memory)", "Remember the kickback", "Whether a lit kickback is still lit on your next ball.", SettingTopic.Rules),
        ("lost ball recovery", "Look for lost balls", "Whether the machine gives up on a ball it can't find after five searches, and serves a new one.", SettingTopic.Rules),
        ("coin ?door ball saver", "Pause the game when the coin door opens", "Whether opening the coin door in the middle of a game puts it on hold. The ball comes back when the door is closed.", SettingTopic.Rules),
        ("coin door disable tilt", "No tilt with the coin door open", "Whether the tilt is ignored while the coin door is open.", SettingTopic.Rules),

        // Things that only matter to a machine made of wood and wire.
        ("gi power saver", "Turn the lights down when idle", "How long the machine waits, with nobody playing, before it dims its lights to save power.", SettingTopic.Hardware),
        ("power save level", "Brightness when idle", "How bright the lights stay when the machine dims them to save power.", SettingTopic.Hardware),
        ("flash lamps?( power)?", "Flash lamp strength", "How brightly the flash lamps flash. Off means they don't flash at all.", SettingTopic.Hardware),
        ("coils? pulse( power)?", "Coil strength", "How hard the real machine's coils kick. It was made to even out weak or strong wall power.", SettingTopic.Hardware),
        ("# tickets per award", "Tickets for a prize", "How many tickets the machine pays for each prize.", SettingTopic.Hardware),
        ("tickets to award", "Tickets for a prize", "How many tickets the machine pays for each replay, when it pays tickets.", SettingTopic.Hardware),
        ("coin meter", "Coin counter", "Whether the real machine has a mechanical counter for its coins.", SettingTopic.Hardware),
        ("right book(keeping)? auto-reset", "Clear the recent counts", "The machine counts recent games apart from all games. On clears the recent counts every 2,000 plays, and off lets them run to 10,000.", SettingTopic.Hardware),
        ("ticket exp\\.? board", "Ticket board fitted", "Whether the real machine has the board that runs a ticket dispenser.", SettingTopic.Hardware),
        ("ticket disp\\. installed|euro\\. token disp\\.", "Ticket or token dispenser fitted", "Whether the real machine has a dispenser for tickets or tokens.", SettingTopic.Hardware),
        ("uk coin mech\\. type", "British coin slot", "Which British coin slot the real machine has.", SettingTopic.Hardware),
        ("clean game every", "Games until a cleaning reminder", "After this many games the machine reminds its owner to clean it.", SettingTopic.Hardware),
        ("tech alert warning", "When to report faults", "When the machine shows the list of faults it has found in itself.", SettingTopic.Hardware),
        ("ticket dispenser", "Ticket dispenser", "Which ticket dispenser the real machine has.", SettingTopic.Hardware),
        ("max\\.? tick\\.?/player", "Most tickets for a player", "How many tickets one player can win in a game.", SettingTopic.Hardware),
        ("bill validator( message)?", "Bill reader fitted", "Whether the real machine has a reader for paper money. The display then asks for bills as well as coins.", SettingTopic.Hardware),
        ("q24 option", "What the spare output drives", "What is connected to one spare output (transistor Q24) of the real machine, such as a coin meter or a knocker.", SettingTopic.Hardware),
        ("shaker motor \\(optional\\)", "Shaker motor", "How much the game uses the shaker motor, on machines that have one.", SettingTopic.Hardware),
        ("fast boot", "Fast start", "Whether the machine skips its information screens when it is turned on.", SettingTopic.Hardware),
        ("location id", "Location number", "A number an operator can give the place where the machine stands.", SettingTopic.Hardware),
        ("game id", "Machine number", "A number an operator can give this machine.", SettingTopic.Hardware),
    ];

    private static readonly (Regex Pattern, string Name, string Explanation, SettingTopic Topic)[] Known =
        Common.Select(entry => (new Regex("^(?:" + entry.Pattern + ")$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), entry.Name, entry.Explanation, entry.Topic)).ToArray();

    /// <summary>The makers' short forms, spelled out. Longer ones first, so that "Ex. Ball" is not read as "Ex." and "Ball".</summary>
    private static readonly (Regex Pattern, string Words)[] Short = new (string, string)[]
    {
        (@"(?<=[A-Z]):(?=[A-Z])", ": "), (@"\bAvg Min/Game\b", "average minutes per game"), (@"(?<=\d )MIL\b", "million"),
        (@"\bA\.A\.B\.", "add-a-ball "), (@"\bS\.J\.P\.|\bS\.J\.(?![A-Z]\.)", "super jackpot "), (@"\bJP\.", "jackpot "), (@"\bM\.KILL\b", "multi-kill"), (@"\bEBs\b", "extra balls"), (@"\bM-Ball\b", "multiball"), (@"\bElec\.? ?Co\b", "electric company"), (@"\bAdv\b\.?", "advance"), (@"\bEx\.\s?Balls\b", "extra balls"), (@"\bRev\.", "reverse "), (@"\bX[-.]BOWS\b", "crossbows"), (@"\bX[-.]BOW\b", "crossbow"), (@"(?<![A-Z]\.)\bS\.S\.", "skill shot "),
        (@"\bCarry\.\s*(Ball/Ball|B\. to B\.)|\bCarryover Ball/Ball", "carries over from ball to ball"), (@"\bCarry\.", "carries over"), (@"\bBall/Ball\b", "from ball to ball"),
        (@"\bAddt?l\.", "additional "), (@"\bAd\.(?=\s)", "additional "), (@"\bStr?t\.(?=\s)|\bStart\.", "starting "), (@"\bTgts?\.", "target "), (@"\bCompl\.|\bCmp\.", "completions "), (@"\bInit\.?(?=\W|$)", "at the start"),
        (@"\bW/(?=\s|[A-Z])", "with "), (@"\bElec\.", "electric "), (@"\bMini ?PF\b", "mini playfield"), (@"\bMbr\.", "member "), (@"\bAwd\.", "award "), (@"\bPsns\.", "positions "), (@"\bProg\.", "progress "), (@"\bPerm\.", "permanent "), (@"\bSup\.", "supplies "), (@"#(?=\s)", "number of"),
        (@"\b1ST\b", "first"), (@"\b2ND\+", "second and later"), (@"\b2ND\b", "second"), (@"\b3RD\b", "third"), (@"\bThreshhold\b", "threshold"), (@"&&", "and"),
        (@"\bE\.\s?B\.", "extra ball "), (@"\bEx\.?\s?B(all|\.)(?=\W|$)", "extra ball"), (@"\bEB\b", "extra ball"), (@"\bExtraball\b", "extra ball"),
        (@"\bB\.I\.P\.", "ball in play "), (@"\bHSTD\b", "high score"), (@"\bH\.S\.", "high score "),
        (@"\bEx\.", "extra "), (@"\bA-?Mode\b", "idle"), (@"\bAttr(act|ct|\.)?(\s+Mode)?(?=\W|$)", "idle"),
        (@"(?<![A-Z]\.)\bM\.B\.", "multiball "), (@"\bMball\b|\bMB\b", "multiball"), (@"\bE\.\s?BALL\b", "extra ball"), (@"\bMbrs\.", "members "), (@"\bNum\.", "number of "), (@"\bJ(ack|ak)?pot\b", "jackpot"), (@"\bGI\b", "general lighting"),
        (@"\bMax\.?(?=\W|$)", "most"), (@"\bMin\.?(?=\W|$)", "least"), (@"\bMem\.?(?=\W|$)", "memory"), (@"\bDiff\.?(?=\W|$)", "difficulty"),
        (@"\bPerce?nt\.?(?=\W|$)|\bPercntage\b", "percentage"), (@"\bPct\.?(?=\W|$)", "percentage"), (@"\bVol\.", "volume "), (@"\bIllum\.", "lighting "),
        (@"\bDis\.", "disable "), (@"\bDiv\.", "diverter "), (@"\bRel\.", "release "), (@"\bTrn\.", "train "), (@"\bLt\b\.?", "left"), (@"\bRt\b\.?", "right"),
        (@"(?<![A-Z]\.)\bL\.(?![A-Z]\.)", "left "), (@"(?<![A-Z]\.)\bR\.(?![A-Z]\.)", "right "), (@"\bSnds\b", "sounds"), (@"\bLaunchr\b", "launcher"), (@"\bBrokn\b", "broken"), (@"\bBckup\b|\bBackup\b", "starting"),
        (@"\bAux\b", "extra"), (@"\bPlyr\b", "player"), (@"\bCred\.?(?=\W|$)", "credit"), (@"\bChamp\.?(?=\W|$)", "champion"), (@"\bTick\.", "ticket "),
        (@"\bSw\.\+?", "switch "), (@"\bInc\.", "increase "), (@"\bNo\.\s?(?=of)", "number "), (@"\bMult\.", "multiplier "), (@"\bPts\.?(?=\W|$)", "points"), (@"\bSec\.?(?=\W|$)", "seconds"),
    }.Select(entry => (new Regex(entry.Item1, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), entry.Item2)).ToArray();

    /// <summary>What whole families of a game's own settings do, going by how their names end or begin.</summary>
    private static readonly (Regex Pattern, string Explanation, SettingTopic Topic)[] Families = new (string, string, SettingTopic)[]
    {
        (@" champion awards?$", "What a player wins for taking this champion's place.", SettingTopic.HighScores),
        (@" champion$", "The result this champion's place starts with when high scores are reset.", SettingTopic.HighScores),
        (@" (difficulty|criterion)$", "How hard this part of the game is to start and to finish.", SettingTopic.Rules),
        (@" carries over( from ball to ball)?$| carryover$", "Whether your progress here is kept for your next ball.", SettingTopic.Rules),
        (@" timer reset$", "Whether this part of the game's timer goes back to the start while it runs.", SettingTopic.Rules),
        (@"letters spotted$", "How many of the letters are already lit when this part of the game starts.", SettingTopic.Rules),
        (@"\bstarting .*(hits|shots|letters|completions)\b", "How much it takes the first time in a game.", SettingTopic.Rules),
        (@"\badditional .*(hits|shots|loops|completions)\b", "How much more it takes each time after the first.", SettingTopic.Rules),
        (@" for multi-kill$", "How much of this it takes to light a multi-kill.", SettingTopic.Rules),
        (@"^first .* extra ball$|extra ball at$", "How much of this it takes to light the first extra ball.", SettingTopic.Awards),
        (@"^second and later .* every$", "How much more of this it takes each time after the first.", SettingTopic.Awards),
        (@"^additional .* extra balls$", "How much more of this it takes to light each extra ball after the first.", SettingTopic.Awards),
        (@"^maximum .* extra balls$", "How many extra balls can be won this way.", SettingTopic.Awards),
        (@"jackpot lit every$", "How much of this it takes to light a jackpot.", SettingTopic.Rules),
        (@"lit at game start$", "Whether this is already lit when a game begins.", SettingTopic.Rules),
        (@" enabled$", "Whether this part of the machine is used. Leave it on unless you know you need it off.", SettingTopic.Hardware),
        (@" kick power$", "How hard the ball is kicked out here.", SettingTopic.Hardware),
        (@"(?<!^freeze) (timer|time)$", "How long this part of the game lasts.", SettingTopic.Rules),
        (@" memory$", "Whether your progress here is kept for your next ball.", SettingTopic.Rules),
        (@"^memory for ", "Whether this is kept for your next ball.", SettingTopic.Rules),
        (@"^disable |^extra ball ?disable", "Turns this part of the machine off. It was made for running a real machine with a broken part, so leave it off unless you know you need it.", SettingTopic.Hardware),
    }.Select(entry => (new Regex(entry.Item1, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant), entry.Item2, entry.Item3)).ToArray();

    /// <summary>True for entries that are no settings: places the maker left empty, or that nobody has worked out.</summary>
    public static bool IsBlank(string label) => Blank().IsMatch(label.Trim());

    [GeneratedRegex(@"^(\?+|null|.*\bnull\b.*|unused.*|not used.*|unknown.*|must be on|misc\b.*|game (setting|adjust(ment)?|option)( dip)? ?#?\d+|options?|.*\bdip\s*[a-z]?\d+|s?\d+)$", RegexOptions.IgnoreCase)]
    private static partial Regex Blank();

    /// <summary>A setting's label in plain words, with what it does.</summary>
    /// <param name="label">The label as the machine's menu, its map or the table's script has it.</param>
    /// <param name="ownRules">True when the setting belongs to this one game rather than to every machine of its kind.</param>
    public static SettingText Describe(string label, bool ownRules)
    {
        var plain = Spaces().Replace(label.Trim().TrimEnd(':'), " ");
        foreach (var (pattern, name, explanation, topic) in Known)
        {
            var match = pattern.Match(plain);
            if (match.Success)
            {
                return new SettingText(name.Length == 0 ? Spell(plain) : match.Result(name), explanation, topic);
            }
        }

        var spelled = Spell(plain);
        foreach (var (pattern, explanation, topic) in OwnRules)
        {
            if (pattern.IsMatch(plain))
            {
                return new SettingText(spelled, explanation, topic);
            }
        }

        foreach (var (pattern, explanation, topic) in Families)
        {
            if (pattern.IsMatch(spelled))
            {
                return new SettingText(spelled, explanation, topic);
            }
        }

        return new SettingText(spelled, null, ownRules ? SettingTopic.Rules : Guess(spelled));
    }

    /// <summary>What a heading says.</summary>
    public static string TitleOf(SettingTopic topic) => topic switch
    {
        SettingTopic.Basics => "The basics",
        SettingTopic.Credits => "Coins and credits",
        SettingTopic.Awards => "Free games and extra balls",
        SettingTopic.HighScores => "High scores",
        SettingTopic.Sound => "Sound",
        SettingTopic.Display => "Display and lights",
        SettingTopic.Rules => "How this game plays",
        _ => "The real machine's hardware",
    };

    /// <summary>A line under a heading, for the ones that need it.</summary>
    public static string? NoteOf(SettingTopic topic) => topic switch
    {
        SettingTopic.Hardware => "These were made for the real machine's parts. Most make no difference in Visual Pinball.",
        _ => null,
    };

    /// <summary>A choice in plain words: capitals calmed down, short forms spelled out, prices written as sentences.</summary>
    public static string Choice(string value, string label)
    {
        var text = value.Trim();
        var price = CoinsForCredits().Match(text);
        if (price.Success && Prices().IsMatch(label))
        {
            return Price(int.Parse(price.Groups["coins"].Value, CultureInfo.InvariantCulture), int.Parse(price.Groups["credits"].Value, CultureInfo.InvariantCulture));
        }

        var worded = CreditsPerCoins().Match(text);
        if (worded.Success)
        {
            return Price(worded.Groups["coins"].Success ? int.Parse(worded.Groups["coins"].Value, CultureInfo.InvariantCulture) : 1, int.Parse(worded.Groups["credits"].Value, CultureInfo.InvariantCulture));
        }

        if (text.StartsWith("incentive:", StringComparison.OrdinalIgnoreCase))
        {
            // "1@2, 2@4": one credit after two coins, another two after four.
            var steps = CreditsAfter().Matches(text).Select(step => $"{Count(step.Groups["credits"].Value, "credit")} after {Count(step.Groups["coins"].Value, "coin")}");
            return "Bonus price: " + string.Join(", ", steps);
        }

        return text.ToLowerInvariant() switch
        {
            "n/a" => "Not set",
            "deutsch" => "German (Deutsch)",
            "francais" => "French (Français)",
            "espanol" => "Spanish (Español)",
            "italiano" => "Italian (Italiano)",
            "auto" => "Automatic",
            "auto %" => "Automatic, by percentage",
            "std." => "Standard",
            "24 hour" or "24-hour" => "24-hour clock",
            "am / pm" or "am/pm" or "12-hour" => "12-hour clock with AM and PM",
            "dd mmm. yy" => "Day, month, year",
            "mmm. dd, yy" => "Month, day, year",
            "seperate" => "Separate",
            _ => Spell(text),
        };
    }

    [GeneratedRegex(@"^(?<coins>\d{1,2})/(?<credits>\d{1,2})$")]
    private static partial Regex CoinsForCredits();

    [GeneratedRegex(@"coin|credit", RegexOptions.IgnoreCase)]
    private static partial Regex Prices();

    [GeneratedRegex(@"^(?<credits>\d{1,2}) credits?/(?:(?<coins>\d{1,2}) )?coins?$", RegexOptions.IgnoreCase)]
    private static partial Regex CreditsPerCoins();

    [GeneratedRegex(@"(?<credits>\d{1,2})@(?<coins>\d{1,2})")]
    private static partial Regex CreditsAfter();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();

    private static string Price(int coins, int credits) => $"{Count(coins, "coin")} for {Count(credits, "credit")}";

    private static string Count(int number, string what) => number == 1 ? $"1 {what}" : $"{number} {what}s";

    private static string Count(string number, string what) => Count(int.Parse(number, CultureInfo.InvariantCulture), what);

    /// <summary>Spells out the short forms and writes the label as a sentence would, keeping names and letters that are no words.</summary>
    internal static string Spell(string label)
    {
        var text = label;
        foreach (var (pattern, words) in Short)
        {
            text = pattern.Replace(text, words);
        }

        text = Spaces().Replace(text, " ").Trim();
        var shouting = !label.Any(char.IsAsciiLetterLower);
        var built = new StringBuilder(text.Length);
        foreach (var word in text.Split(' '))
        {
            // A word of up to three letters is often short for something and is left alone, unless it is a known one.
            built.Append(built.Length > 0 ? " " : "").Append(!shouting ? word : Small().IsMatch(word) ? word.ToLowerInvariant() : Shouted().Replace(word, run => run.Value.ToLowerInvariant()));
        }

        // Only the first letter is raised: a title's other capitals are left as the maker has them, since many are names.
        return built.Length == 0 ? label : char.ToUpperInvariant(built[0]) + built.ToString(1, built.Length - 1);
    }

    [GeneratedRegex(@"^(ON|OFF|YES|NO|OR|AND|OF|TO|THE|AT|IN|ONE|ALL|LOW|BY|FOR|TWO|ANY|DIM|SET|PER|HIT|LIT|MODE|TOP|CAR|ADD|A)$")]
    private static partial Regex Small();

    [GeneratedRegex(@"[A-Z]{4,}|(?<=')S\b|(?<=[A-Z]-)(UP|A)\b|\bADD(?=-)")]
    private static partial Regex Shouted();

    private static SettingTopic Guess(string name)
    {
        bool Has(params string[] words) => words.Any(word => name.Contains(word, StringComparison.OrdinalIgnoreCase));
        return Has("coin", "credit", "price", "pricing") ? SettingTopic.Credits
            : Has("champion", "high score") ? SettingTopic.HighScores
            : Has("replay", "extra ball", "special", "match", "award") ? SettingTopic.Awards
            : Has("sound", "music", "speech", "voice", "tune", "volume") ? SettingTopic.Sound
            : Has("display", "message", "clock", "date") ? SettingTopic.Display
            : Has("ticket", "coil", "motor", "lamp") ? SettingTopic.Hardware
            : SettingTopic.Rules;
    }
}
