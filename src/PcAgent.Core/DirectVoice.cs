namespace PcAgent.Core;

/// <summary>
/// Direct voice system (v0.7.4, user order 2026-12-26):
/// AnyVoiceLab long-form page par direct voice banane jaye;
/// har channel alag, alag Gmail/profile ke hisaab se — naya
/// channel ho to yahi direct page khule. Jitne characters
/// (50,000) ki voice ban sakti hai, video bhi script ke
/// mutabiq utni hi bari hogi (video duration = voice
/// duration). Clips mein voice NAHI hogi; voice + clips sab
/// CapCut mein set hoga: voice track pehle, clips voice ke
/// hisaab se trim/sync.
///
/// Hifazat: login agent kabhi nahi dalti — channel ka
/// Gmail/browser profile user khud kholta hai; yahan sirf
/// masked account label note hota hai. Terms note wahi:
/// AnyVoiceLab free plan par commercial use mana hai,
/// monetization ke liye Premium lazmi (check 2026-12-26).
/// </summary>
public static class DirectVoice
{
    /// <summary>Direct voice page (user diya hua).</summary>
    public const string Url =
        "https://anyvoicelab.com/long-form-text-to-speech-converter/";

    /// <summary>Ek dafa mein zyada se zyada characters.</summary>
    public const int MaxCharacters = 50000;

    /// <summary>App button ka naam (har channel ke voice
    /// connector par).</summary>
    public const string ButtonLabel = "Voice Banao — Direct Page";

    /// <summary>Takreeban bolne ki raftaar: site 50,000
    /// characters ko 1 ghanta kehti hai (~833/minute).
    /// Sirf andaza hai, asal duration voice file se.</summary>
    public const int CharactersPerMinute = 833;

    public const string ClipsNoVoiceNote =
        "Clips mein voice NAHI hogi — clips sirf visuals " +
        "(bina awaz); voice alag AnyVoiceLab se banegi aur " +
        "dono CapCut mein set honge.";

    public const string TermsNote =
        "DHYAN — terms check 2026-12-26: AnyVoiceLab Free " +
        "plan par commercial use mana hai; YouTube " +
        "monetization/ads/business ke liye Premium lazmi " +
        "hai. Monetized upload ho to pehle Premium ya " +
        "ElevenLabs paid voice approval se chunein.";

    /// <summary>CapCut assembly tartib (voice pehle).</summary>
    public static readonly string[] CapCutSteps =
    {
        "CapCut kholo, naya project (video ka ratio channel " +
        "ke mutabiq).",
        "voice.mp3 sab se pehle timeline ki audio track par " +
        "lagao — video ki kul duration voice ki duration " +
        "jitni hogi, script ke mutabiq.",
        "Clips script ki tartib se voice ke upar lagao; har " +
        "clip us scene ki voice ke hisaab se trim/sync karo.",
        "Clips ki apni audio mute rakho (clips mein voice " +
        "nahi hai, sirf voice.mp3 sunai de).",
        "Animation/effect jo kuch lagna ho sab lagao " +
        "(zoom/pan, transitions), captions voice se sync.",
        "Music halka background mein (voice se neeche).",
        "Export ke baad verify: duration voice ke barabar, " +
        "resolution theek, voice saaf sunai de.",
    };

    /// <summary>
    /// Script ko 50,000 characters ke hisso mein toro —
    /// pehle paragraph, phir jumla, phir lafz ki hadd par,
    /// tartib wahi. Chhoti script ek hi hissa. Har hissa
    /// clipboard mein copy karke direct page par paste hoga.
    /// </summary>
    public static List<string> SplitScript(string? script,
        int maxCharacters = MaxCharacters)
    {
        var text = (script ?? "").Trim();
        var chunks = new List<string>();
        if (text.Length == 0) return chunks;
        if (maxCharacters < 100) maxCharacters = 100;
        var rest = text;
        while (rest.Length > maxCharacters)
        {
            var window = rest[..maxCharacters];
            var cut = LastBoundary(window);
            if (cut < maxCharacters / 2) cut = maxCharacters;
            chunks.Add(rest[..cut].Trim());
            rest = rest[cut..].TrimStart();
        }
        if (rest.Length > 0) chunks.Add(rest);
        return chunks;
    }

    private static int LastBoundary(string window)
    {
        // Paragraph, phir jumla khatam, phir space — jo sab
        // se aakhir mein mile wahi hadd.
        var para = window.LastIndexOf("\n\n",
            StringComparison.Ordinal);
        if (para > 0) return para + 2;
        var sentence = -1;
        for (var i = window.Length - 1; i > 0; i--)
        {
            if (window[i] is '.' or '!' or '?' or '۔' &&
                char.IsWhiteSpace(window[i - 1]) == false)
            { sentence = i + 1; break; }
        }
        if (sentence > 0) return sentence;
        var space = window.LastIndexOf(' ');
        return space > 0 ? space + 1 : -1;
    }

    /// <summary>Script characters se takreeban voice minutes.</summary>
    public static double EstimatedMinutes(int characters) =>
        characters <= 0 ? 0
            : Math.Round(characters / (double)CharactersPerMinute, 1);

    /// <summary>Voice file ki nisbi jagah: Channel/tarikh/
    /// voice.mp3 (tarikh na ho to Channel/voice.mp3).</summary>
    public static string VoiceFileRelativePath(string channelName,
        string uploadDate = "")
    {
        var folder = ChannelRules.FolderName(channelName);
        return ChannelSchedule.TryParseDate(uploadDate, out var d)
            ? folder + "/" + ChannelSchedule.DateFolderName(d) +
              "/voice.mp3"
            : folder + "/voice.mp3";
    }

    /// <summary>
    /// Ek channel ke liye direct voice plan: button, direct
    /// page, channel/Gmail label note, script hisse, takreeban
    /// duration, voice file jagah, clips/CapCut tartib.
    /// </summary>
    public static DirectVoicePlan Plan(string channelName,
        string accountLabelMasked = "", string voiceName = "",
        string? script = null, string uploadDate = "")
    {
        var channel = ChannelRules.CleanName(channelName);
        var chunks = SplitScript(script);
        var characters = (script ?? "").Trim().Length;
        var label = (accountLabelMasked ?? "").Trim();
        var accountNote = label.Length > 0
            ? "Channel \"" + channel + "\" ka Gmail/profile: " +
              label + " — browser mein yahi profile khula ho, " +
              "login aap khud karein, agent password/OTP kabhi " +
              "nahi dalegi."
            : "Channel \"" + channel + "\" ke liye browser mein " +
              "isi channel ka Gmail/profile kholein (naya " +
              "channel ho to bhi yahi direct page khulega); " +
              "login aap khud karein, agent password/OTP kabhi " +
              "nahi dalegi. Account label Connectors page par " +
              "likh dein taake galat Gmail se voice na bane.";
        var minutes = EstimatedMinutes(characters);
        return new DirectVoicePlan(
            ButtonLabel: ButtonLabel,
            Url: Url,
            ChannelName: channel,
            AccountLabelMasked: label,
            AccountNote: accountNote,
            VoiceName: CheckpointRedactor.Clean(voiceName, 80),
            MaxCharacters: MaxCharacters,
            ScriptCharacters: characters,
            ChunkCount: chunks.Count,
            ChunkCharacters: chunks.Select(c => c.Length).ToArray(),
            EstimatedVoiceMinutes: minutes,
            VideoDurationNote: characters > 0
                ? "Video script ke mutabiq utni hi bari hogi " +
                  "jitni voice hai — takreeban " + minutes +
                  " minute (" + characters + " characters). " +
                  "Asal duration voice file se pakki hogi; " +
                  "CapCut mein clips voice ke hisaab se " +
                  "trim/sync honge."
                : "Video script ke mutabiq utni hi bari hogi " +
                  "jitni voice hai (50,000 characters tak ek " +
                  "hissa, takreeban 60 minute). Script dein to " +
                  "andaza duration bhi mil jayegi.",
            VoiceFileRelativePath: VoiceFileRelativePath(
                channel, uploadDate),
            ClipsNote: ClipsNoVoiceNote,
            CapCutSteps: CapCutSteps,
            TermsNote: TermsNote,
            Note: chunks.Count > 1
                ? "Script " + characters + " characters hai — " +
                  chunks.Count + " hisso mein voice banegi " +
                  "(har hissa 50,000 tak). Har hissa clipboard " +
                  "mein copy karke direct page par paste karein, " +
                  "voice download karke tartib se jodein."
                : "Script clipboard mein copy karke direct page " +
                  "par paste karein, channel ki select voice " +
                  "chunein, voice download karein.");
    }

    /// <summary>
    /// Download ki hui voice ko channel/tarikh folder mein
    /// voice.mp3 save karo + verify. Galat channel/tarikh
    /// folder mein save rok; maujooda voice.mp3 overwrite
    /// sirf overwrite=true par.
    /// </summary>
    public static VoiceSaveResult SaveVoiceFile(string sourcePath,
        string destinationRoot, string channelName,
        string uploadDate = "", bool overwrite = false)
    {
        if (string.IsNullOrWhiteSpace(sourcePath) ||
            !File.Exists(sourcePath))
            throw new AgentException(ErrorCodes.NotFound,
                "Voice file nahi mili: " + (sourcePath ?? "") +
                " — pehle direct page se voice download karein.");
        var source = new FileInfo(sourcePath);
        if (source.Length <= 0)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Voice file khali hai (0 bytes) — dobara " +
                "download karein.");
        var ext = source.Extension.ToLowerInvariant();
        if (ext is not (".mp3" or ".wav" or ".m4a" or ".ogg"))
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Voice file audio honi chahiye (mp3/wav/m4a/ogg), " +
                "yeh hai: " + (ext.Length > 0 ? ext : "(koi nahi)"));
        if (string.IsNullOrWhiteSpace(destinationRoot))
            throw new AgentException(ErrorCodes.InvalidCommand,
                "Save ki jagah (destinationRoot) dein — voice " +
                "channel/tarikh folder mein save hogi.");
        var relative = VoiceFileRelativePath(channelName, uploadDate);
        var destination = Path.Combine(destinationRoot,
            relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        if (File.Exists(destination) && !overwrite)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "voice.mp3 pehle se maujood hai: " + destination +
                " — badalna ho to overwrite tasdeeq dein, " +
                "purani voice chup kar nahi mitegi.");
        File.Copy(sourcePath, destination, overwrite);
        return VerifyVoiceFile(destination, channelName, uploadDate);
    }

    /// <summary>
    /// voice.mp3 verify: file hai, khali nahi, audio hai, aur
    /// sahi channel/tarikh folder mein hai (galat folder rok).
    /// </summary>
    public static VoiceSaveResult VerifyVoiceFile(string path,
        string channelName, string uploadDate = "")
    {
        var relative = VoiceFileRelativePath(channelName, uploadDate);
        var normalized = (path ?? "").Replace('\\', '/');
        var inRightFolder = normalized.EndsWith("/" + relative,
            StringComparison.OrdinalIgnoreCase) ||
            string.Equals(normalized, relative,
                StringComparison.OrdinalIgnoreCase);
        if (!inRightFolder)
            throw new AgentException(ErrorCodes.ChannelMismatch,
                "Voice galat folder mein hai: " + path +
                " — sahi jagah \"" + relative + "\" hai " +
                "(channel/tarikh folder). Doosre channel ki " +
                "voice mix nahi hogi.");
        if (!File.Exists(path))
            throw new AgentException(ErrorCodes.NotFound,
                "voice.mp3 nahi mili: " + path);
        var info = new FileInfo(path);
        if (info.Length <= 0)
            throw new AgentException(ErrorCodes.InvalidCommand,
                "voice.mp3 khali hai (0 bytes): " + path);
        return new VoiceSaveResult(
            Path: path,
            RelativePath: relative,
            SizeBytes: info.Length,
            Verified: true,
            Note: "Voice save + verify ho gayi: \"" + relative +
                  "\" (" + info.Length + " bytes). Ab CapCut " +
                  "mein voice track pehle lagao, clips voice " +
                  "ke hisaab se trim/sync karo.");
    }
}

public sealed record DirectVoicePlan(
    string ButtonLabel, string Url, string ChannelName,
    string AccountLabelMasked, string AccountNote,
    string VoiceName, int MaxCharacters, int ScriptCharacters,
    int ChunkCount, int[] ChunkCharacters,
    double EstimatedVoiceMinutes, string VideoDurationNote,
    string VoiceFileRelativePath, string ClipsNote,
    string[] CapCutSteps, string TermsNote, string Note);

public sealed record VoiceSaveResult(
    string Path, string RelativePath, long SizeBytes,
    bool Verified, string Note);
