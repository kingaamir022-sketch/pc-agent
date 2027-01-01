namespace PcAgent.Core;

/// <summary>
/// v0.13.0 CPU/GPU pasand (Aamir: customer/team member ke system
/// mein GPU ho to option mile CPU ya GPU, GPU par working fast,
/// warna CPU normal; slow system nahi banana).
///
/// Sach usool: GPU ka jhoota dawa kabhi nahi. Device asal API/
/// registry se mile tab hi GPU available; na mile to saaf
/// Unknown/CPU. Chhote kaam (click/type/search) GPU se tez nahi
/// hote — woh CPU par hi rahenge, Auto yahi sach bolta hai.
/// GPU asal faida: video encode/decode (NVENC/QuickSync/AMF),
/// CapCut jaisi editing app ko high-performance GPU, bari
/// image/video processing. Sach: bench naap abhi hota hi nahi,
/// is liye Auto kaam ki qisam dekh kar chunta hai aur speed ka
/// dawa kabhi nahi karta. GPU fail ho to CPU fallback,
/// duplicate kaam nahi.
/// </summary>
public sealed record GpuDevice(
    string Name,
    string Vendor,
    long VramBytes,
    string DriverVersion,
    bool Dedicated,
    string Encoder)
{
    public string VramText => VramBytes > 0
        ? $"{VramBytes / (1024.0 * 1024 * 1024):0.0} GB"
        : "Unknown";
}

public sealed record GpuDecision(
    string RequestedMode,
    string Effective,
    bool GpuAvailable,
    GpuDevice? Device,
    string Reason);

public static class GpuCompute
{
    public const string ModeCpu = "cpu";
    public const string ModeGpu = "gpu";
    public const string ModeAuto = "auto";

    public static string NormalizeMode(string? mode) =>
        (mode ?? "").Trim().ToLowerInvariant() switch
        {
            ModeCpu => ModeCpu,
            ModeGpu => ModeGpu,
            _ => ModeAuto,
        };

    /// <summary>Naam se vendor — pehchan na ho to Unknown,
    /// andaza nahi.</summary>
    public static string VendorFromName(string? name)
    {
        var n = (name ?? "").ToLowerInvariant();
        if (n.Contains("nvidia") || n.Contains("geforce") ||
            n.Contains("quadro") || n.Contains("rtx") ||
            n.Contains("gtx"))
            return "NVIDIA";
        if (n.Contains("amd") || n.Contains("radeon") ||
            n.Contains("advanced micro"))
            return "AMD";
        if (n.Contains("intel") || n.Contains("uhd graphics") ||
            n.Contains("iris") || n.Contains("arc"))
            return "Intel";
        return "Unknown";
    }

    /// <summary>Hardware video encoder jo is vendor par aam tor
    /// par hota hai. Asal istemal se pehle encoder ki maujoodgi
    /// check lazmi hai — yah sirf raasta batata hai, dawa nahi.</summary>
    public static string EncoderFor(string vendor) => vendor switch
    {
        "NVIDIA" => "NVENC",
        "AMD" => "AMF",
        "Intel" => "QuickSync",
        _ => "Unknown",
    };

    /// <summary>Basic/Remote software adapter asal GPU nahi:
    /// Microsoft Basic Display/Render, Remote Display Adapter
    /// waghera kabhi GPU nahi gine jate — VRAM kitna bhi likha
    /// ho. Remote session mein yahi adapter aksar akela dikhta
    /// hai aur purana code use GPU gin leta tha.</summary>
    public static bool IsExcludedAdapter(string? name)
    {
        var n = (name ?? "").ToLowerInvariant();
        return n.Contains("basic display") ||
            n.Contains("basic render") ||
            n.Contains("microsoft basic") ||
            n.Contains("remote display") ||
            n.Contains("remote desktop display") ||
            n.Contains("indirect display");
    }

    /// <summary>Dedicated GPU hai? Naam/VRAM se: NVIDIA/AMD
    /// aam tor par dedicated, Intel UHD/Iris integrated, Arc
    /// dedicated bhi ho sakta hai — VRAM 2GB+ ho to dedicated.</summary>
    public static bool IsDedicated(string name, string vendor,
        long vramBytes)
    {
        var n = (name ?? "").ToLowerInvariant();
        if (IsExcludedAdapter(name))
            return false;
        if (vendor is "NVIDIA" or "AMD") return true;
        if (vendor == "Intel")
            return n.Contains("arc") && vramBytes >= 2L << 30;
        return vramBytes >= 2L << 30;
    }

    public static GpuDevice MakeDevice(string name,
        long vramBytes, string? driverVersion)
    {
        var vendor = VendorFromName(name);
        return new GpuDevice(
            string.IsNullOrWhiteSpace(name) ? "Unknown" : name.Trim(),
            vendor,
            Math.Max(0, vramBytes),
            string.IsNullOrWhiteSpace(driverVersion)
                ? "Unknown" : driverVersion.Trim(),
            IsDedicated(name, vendor, vramBytes),
            EncoderFor(vendor));
    }

    /// <summary>Sab se behtar GPU: dedicated pehle, phir zyada
    /// VRAM. Microsoft Basic/remote adapter GPU nahi gina jata.</summary>
    public static GpuDevice? Best(IReadOnlyList<GpuDevice> devices) =>
        devices
            .Where(d => !IsExcludedAdapter(d.Name) &&
                        (d.Vendor != "Unknown" ||
                         d.VramBytes >= 2L << 30))
            .OrderByDescending(d => d.Dedicated)
            .ThenByDescending(d => d.VramBytes)
            .FirstOrDefault();

    /// <summary>
    /// Faisla: mode + device + kaam ki qisam + naap (ho to).
    /// taskKind: video | image | ui | general.
    /// - cpu mode: hamesha CPU.
    /// - gpu mode: GPU ho to GPU, na ho to CPU + saaf wajah
    ///   (button UI mein band hota hai, phir bhi crash nahi).
    /// - auto: video/image par GPU (dedicated ho to), chhote
    ///   ui/general kaam CPU (GPU transfer ulta slow karta hai).
    ///   Naap dono ka ho to tez wala, barabar par CPU.
    /// </summary>
    public static GpuDecision Decide(string? mode,
        IReadOnlyList<GpuDevice> devices, string taskKind = "general",
        double? cpuMs = null, double? gpuMs = null)
    {
        var requested = NormalizeMode(mode);
        var best = Best(devices);
        bool available = best is not null;
        if (requested == ModeCpu)
            return new(requested, ModeCpu, available, best,
                "Aap ne CPU chuna hai — kaam CPU par hoga.");
        if (!available)
            return new(requested, ModeCpu, false, null,
                "Is PC par GPU nahi mila (Unknown) — kaam CPU " +
                "par normal chalega, koi rukawat nahi.");
        if (requested == ModeGpu)
            return new(requested, ModeGpu, true, best,
                $"GPU chuna hai: {best!.Name} ({best.VramText}). " +
                "Video/editing kaam GPU ko milega, chhote " +
                "click/type CPU par rahenge. Bench naap abhi " +
                "nahi hota — speed ka dawa nahi.");
        // Auto
        if (cpuMs is > 0 && gpuMs is > 0)
        {
            bool gpuFaster = gpuMs < cpuMs;
            return new(requested,
                gpuFaster ? ModeGpu : ModeCpu, true, best,
                gpuFaster
                    ? $"Naap: GPU {gpuMs:0}ms, CPU {cpuMs:0}ms — " +
                      "GPU tez hai, Auto ne GPU chuna."
                    : $"Naap: CPU {cpuMs:0}ms, GPU {gpuMs:0}ms — " +
                      "CPU tez hai, Auto ne CPU chuna.");
        }
        var kind = (taskKind ?? "").Trim().ToLowerInvariant();
        if (kind is "video" or "image" or "editing")
            return new(requested, ModeGpu, true, best,
                $"Auto: {kind} kaam GPU ({best!.Name}, " +
                $"{best.Encoder}) ko milega. Bench naap abhi " +
                "nahi hota, is liye speed ka dawa nahi — asal " +
                "speed kaam aur app par hai.");
        return new(requested, ModeCpu, true, best,
            "Auto: chhota kaam CPU par rahega; video/" +
            "editing par GPU khud lag jayega. Bench naap " +
            "abhi nahi hota.");
    }

    // ---- Windows Graphics preference (per-app GPU pasand) ----
    // HKCU\Software\Microsoft\DirectX\UserGpuPreferences
    // value: "GpuPreference=2;" high performance (dedicated GPU),
    // "GpuPreference=1;" power saving, "GpuPreference=0;" default.
    // Yah wahi setting hai jo Windows Settings > Graphics mein
    // app ke liye banti hai. Sirf user ki ijazat (app mein GPU
    // chunna / button dabana) par likhi jati hai.

    public static string PreferenceValue(string mode) =>
        NormalizeMode(mode) switch
        {
            ModeGpu => "GpuPreference=2;",
            ModeCpu => "GpuPreference=1;",
            _ => "GpuPreference=0;",
        };

    public static string ParsePreference(string? value)
    {
        var v = (value ?? "").Replace(" ", "");
        if (v.Contains("GpuPreference=2")) return ModeGpu;
        if (v.Contains("GpuPreference=1")) return ModeCpu;
        return ModeAuto;
    }

    /// <summary>Preference lagne ke baad sach detail — mode ke
    /// hisaab se. Auto par wapas lane ko "high-performance GPU
    /// mil gayi" kehna jhoot tha.</summary>
    public static string PreferenceDetail(string mode) =>
        NormalizeMode(mode) switch
        {
            ModeGpu => "CapCut ko high-performance GPU " +
                "pasand mil gayi. CapCut band karke dobara " +
                "kholo, tab GPU lagega.",
            ModeCpu => "CapCut ko power-saving (CPU) pasand " +
                "mil gayi. CapCut band karke dobara kholo, " +
                "tab lagegi.",
            _ => "CapCut ki GPU pasand wapas Auto (Windows " +
                "default) ho gayi. CapCut band karke dobara " +
                "kholo, tab lagegi.",
        };

    /// <summary>CapCut ke andar hardware acceleration ki guide.
    /// Agent CapCut ki andar wali setting andazay se nahi
    /// badalta — Windows preference agent lagata hai, CapCut
    /// setting user ko saaf steps mein batayi jati hai.</summary>
    public static readonly string[] CapCutGuide =
    {
        "CapCut kholo, upar dayein Settings (gear) dabao.",
        "Performance / Hardware acceleration wala option ON karo " +
        "(naam version se badal sakta hai).",
        "Export par hardware encoding (GPU) chuno agar option mile.",
        "CapCut band karke dobara kholo — Windows GPU pasand " +
        "nayi launch par lagti hai.",
    };

    /// <summary>UI button halat: GPU na ho to GPU button band +
    /// wajah; ho to naam/VRAM ke saath on.</summary>
    public static (bool GpuButtonEnabled, string GpuButtonText,
        string Note) UiState(IReadOnlyList<GpuDevice> devices)
    {
        var best = Best(devices);
        if (best is null)
            return (false, "GPU (nahi mila)",
                "Is PC par GPU nahi mila — CPU normal chalega. " +
                "GPU lag jaye to yah button khud on ho jayega.");
        return (true,
            $"GPU — {best.Name} ({best.VramText})",
            $"{best.Name} ({best.VramText}), driver " +
            $"{best.DriverVersion}, video encoder " +
            $"{best.Encoder}. Video/editing GPU ko milega, " +
            "chhote kaam CPU par. Bench naap abhi nahi " +
            "hota — speed ka dawa nahi.");
    }
}
