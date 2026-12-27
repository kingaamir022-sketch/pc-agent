namespace PcAgent.Core;

/// <summary>v0.9.7 rukna-report: kaam darmiyan mein rukay to
/// khamoshi nahi — har failure ke saath saaf Roman Urdu report:
/// wajah, kahan ruka, kya ho gaya, kya baqi, agla step, aur
/// dobara koshish/resume mehfooz hai ya nahi. Aadha kaam
/// kamyab kabhi na lage.</summary>
public static class StopReport
{
    public static object Build(string code, string type, string message,
        int? completed = null, int? total = null,
        int? failedIndex = null)
    {
        var (reason, next, retrySafe, resumeSafe) = Classify(code);
        int? remaining = completed is not null && total is not null
            ? Math.Max(0, total.Value - completed.Value) : null;
        string where = failedIndex is not null
            ? $"{type} ke action {failedIndex.Value + 1}" +
              (total is not null ? $"/{total.Value}" : "") + " par"
            : type.Length > 0 ? $"{type} par" : "kaam ke darmiyan";
        string done = completed is not null && total is not null
            ? $"{completed.Value}/{total.Value} ho gaya"
            : "yeh step mukammal nahi hua";
        string baqi = remaining is not null
            ? $"{remaining.Value} baqi hai"
            : "baqi kaam wahin se hoga jahan ruka";
        return new
        {
            stopped = true,
            reasonCode = code,
            reason,
            where,
            done,
            remaining = baqi,
            nextStep = next,
            retrySafe,
            resumeSafe,
            message,
            report = $"Kaam ruk gaya — wajah: {reason}. " +
                     $"Kahan: {where}. Ho gaya: {done}. " +
                     $"Baqi: {baqi}. Agla step: {next}",
        };
    }

    private static (string Reason, string Next, bool Retry,
        bool Resume) Classify(string code) => code switch
    {
        ErrorCodes.Stopped => (
            "agent STOP mode mein hai",
            "PC par app se Dobara ON karein, phir login karke " +
            "kaam wahin se dobara kahein", false, true),
        ErrorCodes.LoginRequired => (
            "app mein login nahi hai ya session khatam ho gaya",
            "PC par app mein Gmail+password se login karein " +
            "(password chat mein kabhi nahi), phir kaam dobara " +
            "kahein", false, true),
        ErrorCodes.LoginFreshRequired => (
            "fresh login chahiye (password app mein dobara)",
            "app mein password dobara likhein, kaam wahin se " +
            "shuru hoga", false, true),
        ErrorCodes.PermissionOff => (
            "is kaam ki ijazat Ijazat page par OFF hai",
            "app ke Ijazat page se ON karein, phir dobara kahein",
            false, true),
        ErrorCodes.PolicyRefused => (
            "yeh kaam mana hai (policy/ijazat)",
            "yeh kaam nahi hoga; doosra mehfooz tareeqa kahein",
            false, false),
        ErrorCodes.ApprovalRequired => (
            "pehle user ki approval chahiye",
            "approval milte hi kaam wahin se aage badhega",
            false, true),
        ErrorCodes.Timeout => (
            "kaam waqt par mukammal nahi hua (GUI/app atak " +
            "sakta hai; step uncertain hai)",
            "pehle screen dekh kar verify karein ke step hua ya " +
            "nahi, phir sirf baqi hissa dobara karein — poora " +
            "kaam andha dobara nahi", false, true),
        ErrorCodes.RateLimited => (
            "bohat zyada commands ek saath aa gaye",
            "thodi dair ruk kar dobara koshish hogi", true, true),
        ErrorCodes.NotFound => (
            "cheez/file/window nahi mili",
            "sahi naam/jagah check karke dobara kahein",
            false, true),
        ErrorCodes.ChannelRequired or
        ErrorCodes.ChannelMismatch or
        ErrorCodes.ChannelConfirmRequired => (
            "channel wala masla hai (channel chuna nahi ya " +
            "ghalat channel)",
            "sahi channel chun/tasdeeq karke dobara kahein",
            false, true),
        ErrorCodes.VoiceRefused => (
            "yeh kaam voice par nahi hota",
            "chat mein likh kar kahein", false, true),
        ErrorCodes.HealthCritical => (
            "PC ki sehat khatre mein hai",
            "pehle health masla theek karein, phir kaam resume " +
            "hoga", false, true),
        ErrorCodes.TooLarge => (
            "jawab bohat bara hai",
            "chhota hissa/region maang kar dobara karein",
            true, true),
        "device_offline" => (
            "PC Agent offline hai (PC/app band ya internet nahi)",
            "PC on karke app kholein; online hote hi kaam " +
            "wahin se dobara hoga", true, true),
        _ => (
            "kaam ke darmiyan masla aa gaya",
            "wajah dekh kar sirf baqi hissa dobara karein; " +
            "ho gaya hissa dobara nahi hoga", false, true),
    };
}
