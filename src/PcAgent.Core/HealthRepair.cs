namespace PcAgent.Core;

/// <summary>
/// Boot repair stage (user rule 2026-12-24): "agr dunhara chalny par
/// pehly problem ko solve kargi phir kam start karga" — on restart after
/// an auto-shutdown, FIRST solve the problem, THEN resume the work.
///
/// Order: health re-check -> diagnose recorded shutdown cause -> safe
/// auto-repairs from the documented pre-approved list -> re-verify
/// health -> only then fresh-login + resume exact checkpoint step.
/// Destructive steps / driver installs / deleting user files need fresh
/// login + approval. Hardware faults cannot be self-repaired: alert in
/// Roman Urdu with the exact cause and what the user must do, keep work
/// paused safely, never resume into danger, never fake "solved".
/// </summary>
public sealed record HealthRepairPlanItem(
    string ActionCode,
    string FindingCode,
    string RomanUrduTitle,
    bool SafeAutoRepair,
    bool RequiresApproval,
    bool HardwareFault,
    string UserActionRomanUrdu = "");

public sealed record HealthRepairActionResult(bool Success, string Detail);

public static class HealthRepairPlanner
{
    /// <summary>Documented pre-approved safe auto-repair list. Anything
    /// not on this list needs fresh login + approval (or is hardware).</summary>
    public static readonly IReadOnlyList<string> SafeAutoRepairList = new[]
    {
        "reenable_defender_firewall", // Defender/Firewall wapas ON
        "restart_failed_services",    // band zaroori services restart
        "defender_scan_quarantine",   // Defender scan + quarantine
        "block_attacker_ip",          // hamla-awar IP firewall block
        "clear_temp_cache",           // sirf temp/cache saaf
        "reduce_startup_load",        // ghair-zaroori startup bojh kam
        "free_disk_temp_only",        // disk jagah sirf temp se
    };

    /// <summary>Approval-gated repairs (fresh login + user approval).</summary>
    public static readonly IReadOnlyList<string> ApprovalRepairList = new[]
    {
        "free_disk_user_files", // Recycle Bin / purani Windows files delete
        "driver_install",       // driver install/update
    };

    public static List<HealthRepairPlanItem> Plan(
        IReadOnlyList<HealthFinding> findings)
    {
        var plan = new List<HealthRepairPlanItem>();
        void Add(string action, string finding, string title,
            bool safe = true, bool approval = false, bool hardware = false,
            string userAction = "") =>
            plan.Add(new HealthRepairPlanItem(action, finding, title,
                safe, approval, hardware, userAction));

        foreach (var f in findings)
        {
            switch (f.Code)
            {
                case "protection_disabled":
                case "protection_disabled_during_attack":
                    Add("reenable_defender_firewall", f.Code,
                        "Defender aur Firewall wapas ON karna");
                    break;
                case "active_malware":
                    Add("defender_scan_quarantine", f.Code,
                        "Defender scan karke malware quarantine karna");
                    Add("reenable_defender_firewall", f.Code,
                        "Defender aur Firewall wapas ON karna");
                    break;
                case "active_intrusion":
                case "unauthorized_login_attempts":
                    Add("block_attacker_ip", f.Code,
                        "Hamla-awar IP ko firewall mein block karna");
                    Add("defender_scan_quarantine", f.Code,
                        "Defender scan karke malware quarantine karna");
                    Add("reenable_defender_firewall", f.Code,
                        "Defender aur Firewall wapas ON karna");
                    break;
                case "disk_free_critical":
                case "disk_free_low":
                    Add("free_disk_temp_only", f.Code,
                        "Disk ki jagah sirf temp/cache saaf karke khali karna");
                    Add("free_disk_user_files", f.Code,
                        "Recycle Bin / purani files delete karke jagah khali karna",
                        safe: false, approval: true,
                        userAction: "Yeh step aap ki files delete karega, is " +
                                    "liye fresh login + aap ki approval lazmi hai.");
                    break;
                case "ram_pressure_serious":
                case "ram_pressure":
                case "cpu_load_sustained":
                    Add("clear_temp_cache", f.Code, "Temp/cache saaf karna");
                    Add("reduce_startup_load", f.Code,
                        "Ghair-zaroori startup programs ka bojh kam karna");
                    break;
                case "critical_events":
                case "bsod_pattern":
                    Add("restart_failed_services", f.Code,
                        "Band zaroori Windows services restart karna");
                    Add("driver_install", f.Code,
                        "Driver install/update karna",
                        safe: false, approval: true,
                        userAction: "Driver install ke liye fresh login + " +
                                    "aap ki approval lazmi hai.");
                    break;
                case "cpu_overheat_critical":
                case "cpu_overheat_serious":
                    Add("hardware_overheat", f.Code,
                        "CPU overheat hardware masla hai",
                        safe: false, hardware: true,
                        userAction: "PC band karke fan/heatsink ki dhool saaf " +
                                    "karein, thermal paste check karein, hawa " +
                                    "ka rasta khula rakhein. Theek honay tak " +
                                    "kaam resume nahi hoga.");
                    break;
                case "disk_failure_imminent":
                    Add("hardware_disk_failing", f.Code,
                        "Disk kharab honay wali hai (SMART)",
                        safe: false, hardware: true,
                        userAction: "Foran apne data ka backup kisi doosri " +
                                    "disk/USB par karein aur disk badalwayein. " +
                                    "Kharab disk par kaam resume karna data " +
                                    "khatam kar sakta hai.");
                    break;
                case "battery_critical":
                case "battery_low":
                    Add("hardware_battery", f.Code,
                        "Battery khatam honay wali hai",
                        safe: false, hardware: true,
                        userAction: "Charger lagayein aur battery charge " +
                                    "honay dein, phir kaam resume hoga.");
                    break;
                default:
                    Add("restart_failed_services", f.Code,
                        "Band zaroori Windows services restart karna");
                    break;
            }
        }
        // Dedupe by action, keep first (most severe finding first).
        return plan.GroupBy(p => p.ActionCode).Select(g => g.First()).ToList();
    }
}
