"""Roman Urdu security-alert formatter (defensive monitoring only).

Turns one security event JSON object (from the agent's security.events /
security.status commands) into a plain Roman Urdu alert message for chat:
what happened, when (PKT), source IP, approximate location/ISP if known,
and what to do next.

Honest labelling, always included when an IP/location is shown:
IP location is approximate and can be wrong, especially with VPN/proxy;
the exact identity/address behind an IP can only be obtained by
police/court through the ISP.  There is NO hack-back: retaliating against
an attacker is illegal; the lawful route is block locally, preserve
evidence, and report to the FIA Cyber Crime Wing / platform abuse.
"""

from __future__ import annotations

from datetime import datetime, timedelta, timezone

PKT = timezone(timedelta(hours=5), name="PKT")

APPROX_LOCATION_NOTE = (
    "Note: IP ki location sirf takhmini (approximate) hai aur ghalat bhi ho "
    "sakti hai, khaas tor par agar VPN/proxy istemaal hua ho. IP ke peeche "
    "asal shakhs ka naam/pata sirf police/court ISP ke zariye nikalwa sakti "
    "hai — hum khud woh maloomat nahi nikaal sakte."
)
NO_HACK_BACK_NOTE = (
    "Hum attacker ko wapis hack nahi karenge — yeh ghair-qanooni hai. "
    "Sahi tareeqa: IP yahin block karo, saboot (evidence) mehfooz karo, aur "
    "FIA Cyber Crime Wing / platform ko report karo."
)

_EVENT_DESCRIPTIONS = {
    "failed_login": "Bar bar ghalat password se login ki koshish hui",
    "login_failed": "Login ki nakaam koshish hui",
    "brute_force": "Bar bar password azma kar account kholne ki koshish hui (brute force)",
    "port_scan": "PC ke ports scan kiye gaye (hamle ki tayyari ho sakti hai)",
    "malware_detected": "Malware/virus pakra gaya",
    "defender_threat": "Windows Defender ne khatra pakra",
    "firewall_block": "Firewall ne mashkook connection roka",
    "suspicious_connection": "Mashkook bahar ki connection dekhi gayi",
    "suspicious_process": "Mashkook program/process chalta dekha gaya",
    "account_locked": "Account zyada ghalat koshishon par lock ho gaya",
    "new_device_login": "Naye device se login hua",
    "ransomware_activity": "Ransomware jaisi harkat dekhi gayi (files encrypt hone ka khatra)",
    "data_exfiltration": "Data bahar bhejne ki mashkook koshish dekhi gayi",
    "ip_blocked": "Mashkook IP block kar di gayi",
    "attack_detected": "Hamla (attack) detect hua",
}


def _first(event: dict, *keys):
    for key in keys:
        value = event.get(key)
        if value not in (None, ""):
            return value
    return None


def format_pkt_time(value) -> str:
    """ISO-8601 / epoch -> '24 Dec 2026, 05:15 PKT'.  Unknown stays honest."""
    if value in (None, ""):
        return "waqt maloom nahi"
    moment = None
    if isinstance(value, (int, float)):
        # Epoch seconds (or milliseconds if implausibly large).
        seconds = value / 1000 if value > 10_000_000_000 else value
        moment = datetime.fromtimestamp(seconds, tz=timezone.utc)
    elif isinstance(value, str):
        text = value.strip().replace("Z", "+00:00")
        try:
            moment = datetime.fromisoformat(text)
        except ValueError:
            return f"{value} (waqt ki format samajh nahi aayi)"
        if moment.tzinfo is None:
            moment = moment.replace(tzinfo=timezone.utc)
    if moment is None:
        return "waqt maloom nahi"
    return moment.astimezone(PKT).strftime("%d %b %Y, %H:%M PKT")


def format_security_alert(event: dict) -> str:
    """Format one security event dict as a Roman Urdu chat alert."""
    if not isinstance(event, dict):
        raise ValueError("security event must be a JSON object")
    event_type = str(_first(event, "type", "kind", "eventType", "event") or "unknown")
    description = (
        _first(event, "description", "message", "detail", "details")
        or _EVENT_DESCRIPTIONS.get(event_type.lower())
        or f"Security event detect hua ({event_type})"
    )
    when = format_pkt_time(
        _first(event, "timeUtc", "timestampUtc", "timestamp", "time", "ts", "at"))
    source_ip = _first(event, "sourceIp", "sourceIP", "ip", "remoteIp",
                       "remoteAddress", "attackerIp")
    account = _first(event, "account", "username", "user", "device", "deviceName")
    severity = _first(event, "severity", "level")
    action = _first(event, "actionTaken", "action", "response")
    blocked = event.get("blocked")
    location = _first(event, "approximateLocation", "location", "city", "country")
    isp = _first(event, "isp", "provider", "organization", "org")

    lines = ["⚠ Security alert — PC par mashkook harkat detect hui hai."]
    lines.append(f"Kya hua: {description}")
    lines.append(f"Waqt: {when}")
    if severity:
        lines.append(f"Shiddat (severity): {severity}")
    if source_ip:
        lines.append(f"Source IP: {source_ip}")
    else:
        lines.append("Source IP: maloom nahi (event mein IP nahi aaya)")
    if location or isp:
        parts = [str(p) for p in (location, isp) if p]
        lines.append("Takhmini location/ISP: " + ", ".join(parts)
                     + " (approximate — VPN/proxy ho to yeh ghalat ho sakta hai)")
    if account:
        lines.append(f"Mutasir account/device: {account}")
    if action:
        lines.append(f"Agent ne kya kiya: {action}")
    elif blocked is True:
        lines.append("Agent ne kya kiya: source IP block kar di gayi hai.")
    elif blocked is False:
        lines.append("Agent ne kya kiya: abhi IP block nahi hui.")

    lines.append("")
    lines.append("Ab kya karna hai:")
    lines.append("1. Agar yeh harkat aap ki nahi hai, to foran mujhe bataein — "
                 "mein IP block karne aur saboot mehfooz karne mein madad karunga.")
    lines.append("2. Apne ahem accounts ka password badlein aur 2-step "
                 "verification on karein (khaas tor par Gmail/Facebook).")
    lines.append("3. Evidence export karke FIA Cyber Crime Wing ya platform "
                 "ko report karein; mein report ke liye saboot tayyar kar dunga.")
    lines.append("")
    if source_ip or location or isp:
        lines.append(APPROX_LOCATION_NOTE)
    lines.append(NO_HACK_BACK_NOTE)
    return "\n".join(lines)


def annotate_ip_lookup(data):
    """Label an IP-lookup result approximate + VPN/proxy-aware, in place-ish.

    Returns a copy of the data dict with explicit notes added, so whoever
    reads the JSON cannot mistake an approximate location for an identity.
    """
    if not isinstance(data, dict):
        return data
    annotated = dict(data)
    annotated["locationAccuracy"] = "approximate"
    annotated["locationNote"] = (
        "IP location is approximate and may be wrong, especially if a "
        "VPN/proxy was used. " + APPROX_LOCATION_NOTE)
    annotated["identityNote"] = (
        "The exact identity/address behind an IP can only be obtained by "
        "police/court through the ISP. No hack-back/retaliation: block "
        "locally, preserve evidence, report to FIA Cyber Crime Wing / "
        "platform abuse.")
    return annotated
