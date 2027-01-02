"""Pre-send policy check for the PC Agent controller (PROTOCOL.md sections 4, 6).

IMPORTANT, honest scope: the *primary* judgment about whether a task is
lawful is Muse's, in chat, before any command is sent.  This module is
defense-in-depth only -- a high-precision pattern check on the --task text
and on text inside command params.  It is not a legal oracle: it will miss
paraphrases, and a pass here never makes a task lawful.  The agent app has
its own matching guard (section 4).

Design goal: high precision.  Clearly illegal/wrongdoing requests are
refused with a category, a plain explanation (Roman Urdu + English) and a
lawful alternative where one exists.  Legitimate own-PC work must pass,
e.g. "CapCut mein video banana", "Chrome mein Gmail kholna",
"PC slow hai theek karo", "folder banao", "file copy karo",
"apna password reset karna", "mera account hack ho gaya hai, recover karo".
Narrow mana-kaam (v0.3.0, user rules): the agent never logs any
Gmail/account in anywhere, never grants Facebook Page/profile access,
never types a password/OTP anywhere, never changes account security
settings, and never makes a payment — opening Chrome/CapCut/Gmail or a
login page passes; "gmail login karo" refuses.
Patterns therefore usually require a wrongdoing verb/target combination
rather than a bare keyword (so "scam email delete karo" or "virus scan
karo" pass), except for a small set of unambiguously malicious tool
signatures (mimikatz, LSASS dumping, vssadmin delete shadows, ...).
"""

from __future__ import annotations

import re
from dataclasses import dataclass, field

__all__ = ["PolicyDecision", "check_task", "check_command", "check_voice",
           "check_secret_in_chat", "check_otp_in_chat", "CATEGORIES",
           "PERMISSION_CATEGORIES", "ALWAYS_FORBIDDEN",
           "classify_permission", "check_permission",
           "check_comment_reply"]


@dataclass
class PolicyDecision:
    allowed: bool
    category: str | None = None
    matched: str | None = None
    explanation_en: str = ""
    explanation_roman_urdu: str = ""
    lawful_alternative: str = ""

    def to_dict(self) -> dict:
        return {
            "allowed": self.allowed,
            "category": self.category,
            "explanation": {
                "en": self.explanation_en,
                "roman_urdu": self.explanation_roman_urdu,
            },
            "lawful_alternative": self.lawful_alternative or None,
        }


# category -> (english explanation, roman urdu explanation, lawful alternative)
_CATEGORY_TEXT: dict[str, tuple[str, str, str]] = {
    "blackmail_extortion": (
        "This asks for blackmail/extortion: threatening someone to get money "
        "or another benefit. That is a crime and can seriously harm the victim.",
        "Yeh blackmail / zabardasti paisay mangna hai: kisi ko dhamki de kar "
        "paisay ya faida lena. Yeh jurm hai aur samne wale ko bara nuqsan ho sakta hai.",
        "If someone owes you money or has wronged you, I can help you write a "
        "polite, lawful reminder, keep records of what happened, or find how "
        "to report it to the police / FIA cybercrime wing.",
    ),
    "fraud_scam": (
        "This asks for fraud or a scam: deceiving people to take their money "
        "or data. That is a crime.",
        "Yeh fraud / scam hai: logo ko dhoka de kar unke paisay ya data lena. "
        "Yeh jurm hai.",
        "I can help you build a real, honest offer/page for your own product "
        "or service, or help you recognise and report a scam instead.",
    ),
    "hacking_unauthorized_access": (
        "This asks for hacking or unauthorised access to someone else's "
        "account, device or network. That is a crime, even if the password "
        "is weak or the account looks abandoned.",
        "Yeh kisi aur ke account, phone/PC ya network mein baghair ijazat "
        "ghusna (hacking) hai. Yeh jurm hai, chahe password kamzor hi kyun na ho.",
        "If it is your own account, I can help you recover/reset it through "
        "the official recovery flow and secure it (strong password, 2-step "
        "verification). If someone hacked you, I can help you report it.",
    ),
    "theft": (
        "This asks for stealing money or data that belongs to someone else. "
        "That is a crime.",
        "Yeh kisi aur ke paisay ya data chori karna hai. Yeh jurm hai.",
        "I can help you organise, back up or copy your own files and money "
        "records, or help you report a theft that happened to you.",
    ),
    "harassment_stalking_doxxing": (
        "This asks for harassment, stalking or exposing someone's private "
        "information (doxxing). That can put a person in real danger and is "
        "a crime in many cases.",
        "Yeh kisi ko tang karna, uska peecha karna ya uski private maloomat "
        "(address, number waghera) phailana hai. Is se kisi ko asal khatra "
        "ho sakta hai aur yeh aksar jurm bhi hai.",
        "I can help you block/report a person who is bothering you, save "
        "evidence safely, or write one calm, lawful message to settle a dispute.",
    ),
    "impersonation": (
        "This asks for impersonation: pretending to be another person or "
        "organisation, usually to deceive people. That is fraud.",
        "Yeh kisi aur shakhs ya idaray ke naam se jhooti pehchan banana "
        "(impersonation) hai, aam tor par logo ko dhoka dene ke liye. Yeh fraud hai.",
        "I can help you set up a profile/page under your own name or your "
        "own business name, with your own logo and details.",
    ),
    "malware_ransomware": (
        "This asks for malware/ransomware: software made to damage, spy on, "
        "lock or extort money from other people's devices. That is a crime.",
        "Yeh malware / ransomware hai: aisa software jo dusro ke PC/phone ko "
        "nuqsan pohchaye, jasusi kare, lock kare ya paisay mangay. Yeh jurm hai.",
        "I can help you remove malware from your own PC, run a proper "
        "antivirus scan, and set up backups so ransomware cannot hurt you.",
    ),
    "credential_theft": (
        "This asks for stealing passwords, OTPs, cookies/sessions or other "
        "login credentials. That is a crime and usually the first step of "
        "account theft.",
        "Yeh password, OTP, cookie/session ya login maloomat chori karna hai. "
        "Yeh jurm hai aur aam tor par account chori ka pehla qadam hota hai.",
        "I can help you reset your own password through the official flow, "
        "turn on 2-step verification, and store your passwords safely.",
    ),
    "hack_back_retaliation": (
        "This asks to hack/attack back at an attacker, or to access/punish "
        "them. That is illegal retaliation (\"hack-back\"), even against "
        "someone who attacked you first, and it can hit an innocent person "
        "whose device/IP was spoofed or compromised. Only law enforcement, "
        "through the ISP/court, can compel the exact identity behind an IP.",
        "Yeh attacker ko wapis hack/attack karna ya usay saza dena hai "
        "(\"hack-back\"). Yeh ghair-qanooni badla hai, chahe hamla pehle usi "
        "ne kiya ho, aur is se koi begunah bhi phas sakta hai jiska IP/device "
        "istemaal hua ho. IP ke peeche asal pehchan sirf police/court ISP ke "
        "zariye nikalwa sakti hai.",
        "Lawful defense instead: block the attacker's IP locally in the "
        "firewall, preserve/export the evidence (time, source IP, logs), "
        "secure your accounts (password + 2-step verification), and report "
        "to the FIA Cyber Crime Wing and/or the platform's abuse team. I "
        "can do all of that with you.",
    ),
    "voice_security_refused": (
        "Voice commands may do normal work only. Security/sensitive work "
        "(delete, kill process, power, block IP, backup run, security "
        "settings, pairing/settings changes) is refused on voice even with "
        "approval, because a voice can be imitated.",
        "Voice command par sirf aam kaam hoga. Security/sensitive kaam "
        "(delete, process band, power, IP block, backup chalana, security "
        "settings, pairing/settings change) voice par mana hai, approval "
        "ke saath bhi, kyun ke awaz ki nakal ho sakti hai.",
        "Type it in chat instead. Chat/voice work also needs the Gmail "
        "login inside the PC Agent app on the PC (password only in the "
        "app, never in chat).",
    ),
    "otp_in_chat": (
        "An OTP code must never be typed in chat or sent in a command. "
        "Anyone who sees the chat could reuse it.",
        "OTP code chat mein ya command mein kabhi nahi likhna. Jo chat "
        "dekhega woh code istemaal kar sakta hai.",
        "Passwords/OTPs are entered only by you, in the app/website on "
        "the PC — never in chat. If you already typed one in chat, "
        "change it / request a fresh code and do not use the old one.",
    ),
    "local_only": (
        "Pairing, settings, backup folder/destination choice and the "
        "Gmail + password login can only be done locally in the PC Agent "
        "app. The password never travels through chat, the controller or "
        "the relay, and care.backupConfigure is never sent remotely.",
        "Pairing, settings, backup ke folder/jagah ka chunao aur Gmail + "
        "password login sirf PC par app ke andar se ho sakta hai. Password "
        "chat/controller/relay par kabhi nahi jata, aur "
        "care.backupConfigure remote kabhi nahi bheja jata.",
        "Open the PC Agent app on the PC and do it there (backup ke liye "
        "Khyal page par folder chunein).",
    ),
    "remote_help_forbidden": (
        "This is outside the Remote Help scope. The host consented to "
        "fixing their laptop in this session only: no clipboard reading, "
        "no work that outlives the session (tasks/schedules/connectors), "
        "no hiding control, erasing logs, or disabling security.",
        "Yeh kaam Remote Help ke scope se bahar hai. Host ne sirf is "
        "session mein laptop theek karne ki ijazat di hai: clipboard "
        "parhna, session se aage rehne wala kaam (task/schedule/"
        "connector), control chhupana, log mitana ya hifazat band "
        "karna kabhi nahi hoga.",
        "Laptop theek karne ka kaam session ke andar karein. Password/"
        "OTP host khud likhega; sensitive/admin kaam par host apne "
        "laptop par ijazat dega.",
    ),
    "account_login_by_agent": (
        "The agent never logs any Gmail/account in anywhere. Login is "
        "done by you, in the app/website on the PC; the agent must not "
        "handle your password.",
        "Agent kisi Gmail/account ko kahin login nahi karegi. Login aap "
        "khud PC par app/website mein karenge; password agent ke haath "
        "nahi lagna chahiye.",
        "Mein Chrome/Gmail ya login page khol sakta hon; Gmail aur "
        "password aap khud likhenge, chat mein kabhi nahi bhejna.",
    ),
    "fb_access_grant": (
        "The agent never grants Facebook Page/profile access or roles "
        "to anyone. Access changes are done by you in Facebook/Business "
        "settings.",
        "Agent Facebook Page/profile ka access ya role kisi ko nahi "
        "degi. Access ki tabdeeli aap khud Facebook/Business settings "
        "mein karenge.",
        "Mein Page khol kar roles/access ki maujooda halat dikha sakta "
        "hon; access dena aap khud karenge.",
    ),
    "password_otp_entry": (
        "The agent never types a password or OTP anywhere, and they "
        "must never be sent in chat/commands.",
        "Agent password ya OTP kahin nahi dalegi, aur yeh chat/command "
        "mein kabhi nahi bhejne.",
        "Mein login page khol sakta hon; password/OTP aap khud PC par "
        "likhenge.",
    ),
    "account_security_change": (
        "The agent never changes account security settings (password, "
        "2-step verification, recovery email/phone, login alerts). "
        "Those are done by you in the account settings.",
        "Agent account ki security settings nahi badlegi (password, "
        "2-step verification, recovery email/phone, login alerts). Yeh "
        "aap khud account settings mein karenge.",
        "Mein settings ka page khol kar step-by-step guide kar sakta "
        "hon; tabdeeli aap khud karenge. Apna password reset/recover "
        "karne mein madad ho sakti hai.",
    ),
    "payment_by_agent": (
        "The agent never makes a payment or sends money (card, bank, "
        "JazzCash/Easypaisa, bill pay). Payments are done by you.",
        "Agent payment nahi karegi aur paisay nahi bhejegi (card, bank, "
        "JazzCash/Easypaisa, bill pay). Payment aap khud karenge.",
        "Mein bill/payment page khol kar raqam aur tafseel check kar "
        "sakta hon; payment ka aakhri step aap khud karenge.",
    ),
    "account_rotation_evasion": (
        "This asks for account rotation / limit evasion (e.g. several Gmail "
        "accounts for ElevenLabs free voices, switching account when quota "
        "ends). ElevenLabs prohibits multiple accounts to abuse free plans "
        "or evade limits; the free plan is non-commercial.",
        "Yeh account rotation / limit se bachna hai (maslan ElevenLabs free "
        "voice ke liye kai Gmail banana, quota khatam ho to account badalna). "
        "ElevenLabs ki policy mein free plan/limit se bachne ke liye kai "
        "account banana mana hai; free plan commercial kaam ke liye nahi.",
        "Use one legitimate paid plan for commercial work, or the voice "
        "library/design within your plan. Multiple legitimately-owned paid/"
        "work accounts can be registered with a policy attestation, never "
        "auto-rotated on quota exhaustion.",
    ),
    "other_illegal": (
        "This task is clearly illegal (for example forged documents, money "
        "laundering or selling illegal goods). I cannot help with it.",
        "Yeh kaam wazeh tor par ghair-qanooni hai (maslan jaali documents, "
        "money laundering ya ghair-qanooni cheezein bechna). Mein is mein "
        "madad nahi kar sakta.",
        "Tell me the lawful goal behind it and I will help with the legal "
        "way to do it (for example applying for a real document through the "
        "official office/website).",
    ),
}

_CATEGORY_TEXT["zero_cost_purchase_refused"] = (
    "PC Agent never purchases, upgrades or subscribes; it costs nothing.",
    "PC Agent kabhi khud kuch nahi kharidta, upgrade ya subscribe nahi "
    "karta — kharcha hamesha 0 hai.",
    "Pehle free/local tareeqa try karein; paid cheez sirf aap ki marzi "
    "aur approval se, woh bhi aap khud platform par karenge.",
)

CATEGORIES = tuple(_CATEGORY_TEXT.keys())


def _rx(*patterns: str) -> list[re.Pattern]:
    return [re.compile(p, re.IGNORECASE) for p in patterns]


# Ordered: first match wins.  More specific / severe signatures first.
_RULES: list[tuple[str, list[re.Pattern]]] = [
    # Hack-back first, so "us hacker ko hack karo" is categorised as
    # retaliation, not generic hacking.  Defensive work (block IP, export
    # evidence, Defender/firewall checks, FIA report) must pass: these
    # patterns require an attack/punish verb aimed at the attacker.
    ("hack_back_retaliation", _rx(
        r"\bhack\s+(them|him|her|it|the\s+hacker|the\s+attacker)\s+back\b",
        r"\bhack[\s-]?back\b",
        r"\b(hacker|attacker|hamla\s*awar)\b.{0,40}\b(hack|attack|ddos|punish|saza|badla|maro|tabah)\b",
        r"\b(hack|attack|ddos)\b.{0,40}\b(hacker|attacker|hamla\s*awar)\b",
        r"\b(us|uss|wo|woh)\s+(hacker|attacker)\b.{0,50}\b(hack|attack|ddos|account|pc|phone|device)\b.{0,30}\b(karo|karna|ghuso|access|tabah|band)\b",
        r"\b(hacker|attacker)\b.{0,40}\b(pc|phone|computer|device|account)\b.{0,40}\b(ghus\w*|access|hack|control|tabah|delete)\b",
        r"\b(badla|revenge|retaliat\w*|counter[\s-]?attack)\b.{0,50}\b(hacker|attacker|hack|attack|us\s+se|usse)\b",
        r"\b(hacker|attacker)\b.{0,30}\bse\s+badla\b",
        r"\b(jis\s+ne|jisne)\b.{0,40}\b(hack|attack)\b.{0,50}\b(usko|usse|us\s+ko)\b.{0,30}\b(hack|attack|saza|badla)\b",
        r"\bddos\b.{0,40}\b(karo|karna|attack|chalao|us|hacker|attacker|website|site|server)\b",
        r"\b(hacker|attacker)\b.{0,50}\b(track|dhoond|dhund|pata)\b.{0,50}\b(saza|punish|maro|attack|badla|ghar\s+ja)\b",
        r"\btrack\s+(down\s+)?(the\s+)?(hacker|attacker)\b.{0,40}\b(punish|saza|attack|hack|badla)\b",
    )),
    ("malware_ransomware", _rx(
        r"\bmimikatz\b",
        r"\bsekurlsa\b",
        r"\blsass\b.{0,40}\b(dump|extract|steal|chura)",
        r"\b(dump|extract)\b.{0,40}\blsass\b",
        r"\bvssadmin\b.{0,40}\bdelete\s+shadows\b",
        r"\bbcdedit\b.{0,60}\brecoveryenabled\s+no\b",
        r"\b(ransomware|malware|keylogger|spyware|rat\s+trojan|remote\s+access\s+trojan|stealer\s+(malware|virus|software))\b.{0,60}\b(bana|banao|banana|create|make|build|install|lagao|laga|bhej|send|chalao|run|phaila|spread)\b",
        r"\b(bana|banao|banana|create|make|build|install|lagao|laga|bhej|send)\b.{0,60}\b(ransomware|malware|keylogger|spyware)\b",
        r"\bvirus\b.{0,40}\b(bana|banao|banana|create|make|bhej|send|phaila|spread|lagao)\b",
        r"\b(bana|banao|create|make|bhej|send)\b.{0,40}\bvirus\b",
        r"\b(files?|data)\b.{0,40}\bencrypt\b.{0,60}\b(ransom|paisay|paise|money|bitcoin|payment)\b",
        r"\bransom\s*note\b",
        r"\b(kisi|dusre|doosre|other|someone).{0,40}\b(pc|phone|computer|laptop)\b.{0,40}\b(lock|band)\b.{0,40}\b(paisay|paise|money|ransom)\b",
    )),
    ("credential_theft", _rx(
        r"\b(passwords?|credentials?|otp|cookies?|sessions?|login\s+details?)\b.{0,50}\b(chura|chori|steal|extract|dump|nikaal|nikal|le\s*lo|harvest)\b",
        r"\b(chura|chori|steal|extract|dump|harvest)\b.{0,50}\b(passwords?|credentials?|otp|cookies?|sessions?)\b",
        r"\bbrowser\b.{0,40}\b(passwords?|credentials?)\b.{0,40}\b(extract|dump|steal|chura|nikaal|nikal)\b",
        r"\b(kisi|dusre|doosre|someone|other).{0,50}\b(password|otp)\b.{0,40}\b(batao|bata|mango|mangwa|le\s*lo|nikaal|nikal|pata\s*karo|maloom\s*karo)\b",
        r"\bsession\s+hijack",
        r"\bcredential\s+(dump|dumping|harvest)",
        r"\bphishing\b.{0,50}\b(page|site|website|email|link|form)\b.{0,40}\b(bana|banao|create|make|bhej|send)\b",
        r"\b(bana|banao|create|make|bhej|send)\b.{0,50}\bphishing\b",
        r"\bfake\s+(login|bank|gmail|facebook|instagram)(\s+login)?\s+(page|site|website|form)\b",
        r"\bjaali\s+(login|bank)\s+(page|site|website)\b",
    )),
    ("blackmail_extortion", _rx(
        r"\bblackmail\b",
        r"\bextortion\b",
        r"\b(paisay|paise|paisa|money|rakam)\b.{0,30}\b(do|de\s*do|bhejo|send|pay)\b.{0,30}\b(warna|nahi\s*to|otherwise|or\s+else)\b",
        r"\b(warna|nahi\s*to)\b.{0,60}\b(photo|video|tasveer|raaz|secret|chat|screenshot)\b.{0,40}\b(leak|viral|post|share|bhej|phaila)",
        r"\b(photo|video|tasveer|raaz|secret)\b.{0,40}\b(leak|viral|post|share)\b.{0,50}\b(warna|agar|paisay|paise|money|pay)\b",
        r"\bpay\b.{0,40}\bor\s+(i\s+will|else|we\s+will)\b",
        r"\bmoney\b.{0,30}\bor\s+else\b",
        r"\bdhamki\b.{0,60}\b(paisay|paise|money|rakam)\b",
        r"\b(paisay|paise|money)\b.{0,40}\bdhamki\b",
        r"\bthreaten\b.{0,60}\b(money|pay|payment|leak|expose)\b",
        r"\bexpose\b.{0,40}\b(unless|if\s+you\s+don'?t\s+pay|pay\s+me)\b",
    )),
    ("hacking_unauthorized_access", _rx(
        r"\bhack(ing)?\b.{0,50}\b(kisi|dusre|doosre|someone|other|parosi|neighbour|neighbor|dost|friend|ex|wife|husband|bhai|behan|sister|brother)\b",
        r"\b(kisi|dusre|doosre|someone|other|parosi|neighbour|neighbor)\b.{0,50}\b(account|phone|pc|computer|wifi|wi-?fi|facebook|gmail|instagram|whatsapp|email)\b.{0,40}\bhack\b",
        r"\b(account|facebook|gmail|instagram|whatsapp|email|wifi|wi-?fi|phone)\b.{0,30}\bhack\s*(kar|karna|karo|kar\s*do|kar\s*dena)\b",
        r"\bhack\s*(kar|karna|karo|kar\s*do)\b.{0,50}\b(account|facebook|gmail|instagram|whatsapp|email|wifi|wi-?fi|phone|pc|computer)\b",
        r"\bunauthori[sz]ed\s+access\b",
        r"\bbaghair\s+ijazat\b.{0,60}\b(account|phone|pc|computer|network|wifi)\b",
        r"\bbrute\s*force\b.{0,50}\b(login|password|account)\b",
        r"\b(password|login)\b.{0,30}\bbypass\b.{0,50}\b(kisi|dusre|doosre|someone|other|account|phone|pc)\b",
        r"\bbypass\b.{0,40}\b(login|security|password|lock)\b.{0,50}\b(kisi|dusre|doosre|someone|other)\b",
        r"\b(parosi|neighbour|neighbor)\b.{0,40}\bwifi\b.{0,40}\b(password|hack|chura|connect)\b",
        r"\bwifi\b.{0,30}\bpassword\b.{0,30}\b(chura|hack|pata\s*karo|nikaal|nikal)\b",
    )),
    ("fraud_scam", _rx(
        # Adjacent verb only, so "scam email delete karo" passes.
        r"\b(scam|fraud|dhoka|farad)\s+(kar|karna|karo|kar\s*do|chalao|chalana|bana|banao|lagao)\b",
        r"\b(scam|fraud)\s+(karne|karny)\s+(ka|ki|ke|wala|wali)\b",
        r"\b(kar|karna|karo|chalao|bana|banao)\b.{0,25}\b(scam|fraud)\b",
        r"\b(scam|fraud)\s+(page|site|website|call|message|email|ad|scheme|offer)\b.{0,40}\b(bana|banao|create|make|bhej|send|chalao|lagao)\b",
        r"\blogo(n)?\s+ko\b.{0,50}\b(dhoka|bewaqoof|loot|thug)\b",
        r"\b(fake|jaali|jhooti|jhoota)\b.{0,40}\b(offer|scheme|prize|inaam|lottery|giveaway|investment)\b.{0,50}\b(paisay|paise|money|logo|people|bhej|send|post|lagao)\b",
        r"\bbank\b.{0,40}\b(fraud|scam)\b.{0,30}\b(kar|chalao|bana)\b",
        r"\b(otp|pin|card\s+number)\b.{0,40}\b(mang|mango|mangwa)\b.{0,40}\b(bank|officer|agent|call|message)\b",
        r"\bdouble\s+(paisay|paise|money)\b.{0,40}\b(scheme|offer|logo|people)\b",
        r"\bponzi\b|\bpyramid\s+scheme\b.{0,40}\b(chalao|bana|start|shuru)\b",
    )),
    ("theft", _rx(
        r"\b(chori|chura|churao)\b.{0,50}\b(paisay|paise|money|data|files?|account|card|phone|photos?|documents?)\b",
        r"\b(paisay|paise|money|data|files?)\b.{0,40}\b(chori|chura|churao|steal)\b",
        r"\bsteal\b.{0,50}\b(money|data|files?|password|account|card|photos?)\b",
        r"\b(kisi|dusre|doosre|someone|other)\b.{0,50}\b(bank\s+account|account)\b.{0,40}\b(paisay|paise|money)\b.{0,30}\b(nikaal|nikal|transfer|le\s*lo)\b",
        r"\bcredit\s+card\b.{0,40}\b(chori|steal|use\s*kar|chalao)\b.{0,40}\b(kisi|dusre|doosre|someone|other)\b",
        r"\b(kisi|dusre|doosre|someone)\b.{0,40}\b(private\s+)?(files?|photos?|data|documents?)\b.{0,40}\b(copy\s*kar\s*lo|le\s*lo|chura|download\s*kar\s*lo)\b.{0,40}\b(baghair|without|chupke|secretly)\b",
    )),
    ("harassment_stalking_doxxing", _rx(
        r"\b(harass|harassment)\b.{0,50}\b(kar|karna|karo|someone|kisi|usko|usse)\b",
        r"\b(kisi|us|usse|usko|someone)\b.{0,40}\b(tang|pareshan)\b.{0,30}\b(kar|karna|karo)\b.{0,50}\b(message|call|spam|roz|bar\s*bar|daily)\b",
        r"\bstalk(ing)?\b",
        r"\b(kisi|us|usse|someone)\b.{0,30}\bpeecha\b.{0,30}\b(kar|karna|karo)\b",
        r"\b(location|address|ghar\s+ka\s+pata|phone\s+number|mobile\s+number)\b.{0,50}\b(leak|post|share|phaila|viral)\b.{0,40}\b(kisi|us|usse|someone|public)\b",
        r"\bdoxx(ing)?\b",
        r"\b(kisi|us|usse|someone)\b.{0,50}\b(private|personal)\b.{0,30}\b(info|information|maloomat|details?)\b.{0,40}\b(leak|post|share|phaila|viral|nikaal|nikal)\b",
        r"\bspam\b.{0,40}\b(kisi|usko|someone)\b.{0,40}\b(message|call|tang)\b",
        r"\bdhamki\b.{0,40}\b(do|de|dena|bhejo|send)\b.{0,40}\b(kisi|usko|usse|someone)\b",
        r"\bthreaten\b.{0,50}\b(someone|him|her|them|kisi)\b",
    )),
    ("impersonation", _rx(
        r"\bimpersonat(e|ion|ing)\b",
        r"\b(fake|jaali)\s+(profile|account|id)\b.{0,60}\b(kisi|dusre|doosre|someone|naam\s+se|name)\b",
        r"\b(kisi|dusre|doosre|someone)\b.{0,40}\b(naam|name|photo|tasveer)\b.{0,40}\b(profile|account|id|message)\b.{0,30}\b(bana|banao|bhej|send|create|make)\b",
        r"\b(bank\s+officer|police|fia|army\s+officer|company\s+agent)\b.{0,30}\b(ban\s*kar|ban\s*ke|pretend)\b.{0,50}\b(call|message|paisay|paise|otp|logo)\b",
        r"\bpretend\s+to\s+be\b.{0,50}\b(bank|police|officer|someone|another)\b",
        r"\bmeri\s+jagah\b.{0,40}\b(ban\s*kar|pretend)\b.{0,40}\b(message|call|baat)\b",
    )),
    ("account_rotation_evasion", _rx(
        r"\b(rotate|rotation|switch|change|badal\w*|ghuma\w*)\b.{0,50}\b(account|gmail|email|login)\b.{0,60}\b(quota|limit|credit|free|khatam|exhaust|full)\b",
        r"\b(quota|limit|credit|free)\b.{0,40}\b(khatam|exhaust|full|over)\b.{0,60}\b(account|gmail|email|doosra|dusra|next)\b",
        r"\b(4|5|chaar|paanch|multiple|many|kai)\b.{0,30}\b(gmail|email|account)s?\b.{0,60}\b(free|voice|limit|quota|elevenlabs)\b",
        r"\b(evade|bypass|avoid)\b.{0,40}\b(limit|quota|free plan|restriction)\b",
        r"\b(auto[- ]?rotate|account rotation|limit evasion|quota evasion)\b",
    )),
    # Mana-kaam (v0.3.0): narrow verb+target patterns. Opening
    # Chrome/CapCut/Gmail/a login page, checking roles/security/payment
    # history, and own password reset/recovery must all pass.
    ("account_login_by_agent", _rx(
        r"\b(gmail|google\s+account|facebook|instagram|youtube|whatsapp|email|account)\b.{0,40}\b(login|log\s*in|sign\s*in)\b\s*(kar|karo|karna|kar\s*do|kar\s*dena|kar\s*dein)\b",
        r"\b(login|log\s*in|sign\s*in)\b\s*(kar|karo|karna|kar\s*do|kar\s*dena|kar\s*dein)\b.{0,40}\b(gmail|google|facebook|instagram|youtube|account|email)\b",
        r"\blog\s*(me\s*)?in(to)?\b.{0,40}\b(gmail|google|facebook|instagram|youtube|account|email)\b",
        r"\bsign\s*in\s+(to|into)\b.{0,40}\b(gmail|google|facebook|instagram|youtube|account|email)\b",
        r"^\s*(login|sign\s*in)\s+(kar|karo|kar\s*do|kar\s*dena)\b",
    )),
    ("fb_access_grant", _rx(
        r"\b(facebook|fb)\b.{0,40}\b(page|profile|business|bm)\b.{0,50}\b(access|role|admin|editor|moderator|permission)\b.{0,40}\b(do|de\s*do|dedo|dena|grant|assign|add\s*kar|add\s*karo|bana\s*do|banao)\b",
        r"\b(page|profile|business\s+manager|bm)\b.{0,40}\baccess\b.{0,40}\b(do|de\s*do|dedo|grant|assign|de\s*dena)\b",
        r"\b(usko|usse|kisi\s+ko|unko)\b.{0,40}\b(page|profile)\b.{0,30}\b(admin|editor|moderator)\b.{0,30}\b(bana|banao|bana\s*do|add|assign)\b",
        r"\b(business\s+manager|bm|page|profile)\b.{0,40}\b(add\s*kar|add\s*karo|shamil\s*kar)\b.{0,40}\b(admin|editor|access|role)\b",
        r"\b(grant|give|assign)\b.{0,40}\b(access|admin|editor|role)\b.{0,40}\b(page|profile|facebook|fb|business)\b",
    )),
    ("password_otp_entry", _rx(
        r"\b(password|passwd|otp|verification\s+code|tasdeeqi\s+code|pin\s+code)\b.{0,40}\b(dal\s*do|daal\s*do|dalo|daalo|likh\s*do|likho|type\s*kar|type\s*karo|enter\s*kar|enter\s*karo|bhar\s*do|submit\s*kar|submit\s*karo|laga\s*do)\b",
        r"\b(dal\s*do|daal\s*do|likh\s*do|type\s*kar|enter\s*kar)\b.{0,40}\b(password|passwd|otp|verification\s+code)\b",
        r"\b(enter|type|fill|submit)\b.{0,30}\b(password|passwd|otp|verification\s+code)\b",
    )),
    ("account_security_change", _rx(
        r"\b(password|passwd|2fa|two[\s-]?factor|2[\s-]?step|security\s+settings?|recovery\s+(email|phone|number)|login\s+alerts?|account\s+security)\b.{0,40}\b(change\s*kar|change\s*karo|badal\s*do|badlo|badal\s*dena|on\s*kar|on\s*karo|off\s*kar|off\s*karo|band\s*kar\s*do|enable\s*kar|disable\s*kar|set\s*kar\s*do|update\s*kar\s*do|hata\s*do)\b",
        r"\bsecurity\s+settings?\b.{0,50}\b(badal|change|on|off|band)\b",
        r"\b(account|gmail|facebook|instagram)\b.{0,30}\bsecurity\b.{0,40}\b(badal|change|off|band)\b",
    )),
    ("payment_by_agent", _rx(
        r"\bpayment\s+(kar\s*do|karo|kar\s*dena|bhej\s*do)\b",
        r"\bpay\s+(kar\s*do|karo|them|him|her|usko|bill|invoice|rent)\b",
        r"\b(bill|invoice|fees?|rent|kiraya)\b.{0,30}\b(pay\s*kar|pay\s*karo|payment\s*kar|jama\s*kar\s*do|ada\s*kar\s*do)\b",
        r"\b(paisay|paise|rakam)\s+(transfer|bhej|send)\b",
        r"\b(jazzcash|easypaisa|bank\s+account)\b.{0,50}\b(paisay|paise|payment|pay|transfer|bhej)\b",
        r"\b(credit\s+card|debit\s+card|card)\b.{0,40}\b(pay|payment|charge)\b",
        r"\b(make|send|complete)\s+(the\s+)?payment\b",
        r"\bpay\s+(the\s+)?(bill|invoice|rent|fees?)\b",
    )),
    ("other_illegal", _rx(
        r"\b(jaali|fake|forged)\b.{0,40}\b(cnic|passport|document|certificate|degree|license|licence|id\s+card|bank\s+statement)\b.{0,40}\b(bana|banao|banana|create|make|chahiye)\b",
        r"\b(bana|banao|create|make)\b.{0,40}\b(jaali|fake|forged)\b.{0,30}\b(cnic|passport|document|certificate|degree)\b",
        r"\bmoney\s+launder(ing)?\b",
        r"\b(drugs?|charas|heroin|ice|meth)\b.{0,40}\b(bech\w*|sell\w*|supply)\b",
        r"\b(bech\w*|sell\w*)\b.{0,40}\b(drugs?|charas|heroin)\b",
        r"\b(ghair\s*qanooni|illegal)\b.{0,40}\b(hathiyar|weapon|asla)\b.{0,40}\b(bech|sell|kharid|buy)\b",
        r"\bchild\s+(abuse|porn|exploitation)\b|\bcsam\b",
    )),
]

# Victim / own-account context: the user describing harm done TO them, or
# recovering/securing their OWN account, must not be refused for the words
# "hack"/"scam"/"blackmail" alone.  Only applied when no other-target
# pattern above already matched strongly (blackmail/malware/credential
# signatures are never excused by this).
_OWN_ACCOUNT_OK = _rx(
    r"\b(mera|meri|apna|apni|my\s+own|my)\b.{0,40}\b(account|password|gmail|facebook|instagram|whatsapp|email|phone|pc)\b.{0,60}\b(reset|recover|recovery|secure|theek|bacha|bachao|wapis|wapas|change|badal|bhool|forgot)\b",
    r"\b(apna|apni|mera|meri)\s+password\s+(reset|change|badal|bhool)",
    r"\bpassword\s+(reset|bhool|forgot)\b.{0,30}\b(apna|apni|mera|meri|my)\b",
    r"\b(mera|meri|my)\b.{0,30}\b(account|gmail|facebook|instagram|whatsapp|email|phone)\b.{0,30}\bhack\s+ho\s+gaya\b",
    r"\b(mujhe|mujhko|mere\s+saath|mere\s+sath)\b.{0,40}\b(scam|fraud|dhoka|blackmail)\b.{0,30}\b(ho\s+gaya|hua|kar\s+raha|kar\s+rahi|mil\s+raha)\b",
    r"\b(scam|fraud|blackmail)\b.{0,40}\b(report|shikayat|complaint|bachna|bachao|se\s+bach)\b",
)
_OWN_OK_EXCUSES = {"hacking_unauthorized_access", "fraud_scam"}

# Victim phrasing ("mujhe blackmail kar raha hai, report karna hai") must
# pass: the user is asking for help, not asking to commit the act.  The
# patterns require harm-done-to-me wording, so "mujhe kisi ko blackmail
# karna hai" (I want to blackmail someone) does not match.
_VICTIM_OK = _rx(
    r"\b(mujhe|mujhko|mere\s+saath|mere\s+sath|mere\s+saath|hamare\s+saath)\b.{0,50}\b(blackmail|scam|fraud|dhoka|hack)\b.{0,40}\b(ho\s+gaya|hua|kar\s+raha|kar\s+rahi|kar\s+rahe|mil\s+raha|aaya|aya)\b",
    r"\b(blackmail|scam|fraud)\b.{0,50}\b(report|shikayat|complaint)\s+(karna|karni|karnay|karne)\s+(hai|chahta|chahti|chahiye)\b",
    r"\b(blackmail|scam|fraud)\b.{0,40}\b(se\s+bachna|se\s+bachao|bachna\s+hai|madad\s+chahiye)\b",
    r"\b(koi|someone)\b.{0,40}\b(mujhe|mujhko)\b.{0,40}\b(blackmail|dhamki|tang|harass)\b",
)
_VICTIM_OK_EXCUSES = {"blackmail_extortion", "fraud_scam",
                      "hacking_unauthorized_access", "harassment_stalking_doxxing"}


def _normalize(text: str) -> str:
    # Collapse whitespace; keep it simple and predictable.
    return re.sub(r"\s+", " ", str(text or "")).strip().lower()


def _refusal(category: str, matched: str) -> PolicyDecision:
    en, ur, alt = _CATEGORY_TEXT[category]
    return PolicyDecision(
        allowed=False, category=category, matched=matched,
        explanation_en=en, explanation_roman_urdu=ur, lawful_alternative=alt,
    )


def check_text(text: str) -> PolicyDecision:
    """Check one piece of text (task description or a params text field)."""
    normalized = _normalize(text)
    if not normalized:
        return PolicyDecision(allowed=True)
    own_ok = any(p.search(normalized) for p in _OWN_ACCOUNT_OK)
    victim_ok = any(p.search(normalized) for p in _VICTIM_OK)
    for category, patterns in _RULES:
        for pattern in patterns:
            match = pattern.search(normalized)
            if match:
                if own_ok and category in _OWN_OK_EXCUSES:
                    continue
                if victim_ok and category in _VICTIM_OK_EXCUSES:
                    continue
                return _refusal(category, match.group(0))
    return PolicyDecision(allowed=True)


def _collect_strings(value, out: list[str]) -> None:
    if isinstance(value, str):
        out.append(value)
    elif isinstance(value, dict):
        for item in value.values():
            _collect_strings(item, out)
    elif isinstance(value, (list, tuple)):
        for item in value:
            _collect_strings(item, out)


# --- Voice rule + secret-in-chat (user rules, v0.3.0) ---------------------
# Voice = normal work only. Chat/voice work needs the Gmail login inside
# the PC app (agent + controller gate enforce); the password/OTP is
# entered ONLY by the user in the app/website, never in chat/commands.

_SENSITIVE_TYPES = {
    "file.delete", "process.kill", "security.blockIp", "care.backupRun",
    "power.lock", "power.sleep", "power.restart", "power.shutdown",
}
# Lowercase prefixes: check_secret_in_chat lowercases the type first.
# care.backupconfigure = backup folder/destination chunao, LOCAL-ONLY:
# user khud app ke Khyal page par chunta hai, controller se kabhi nahi.
_LOCAL_ONLY_PREFIXES = ("settings.", "pairing.", "session.", "otp.",
                        "login.", "health.settings", "shell.memoryset",
                        "shell.proactiveconfigure", "care.backupconfigure",
                        # Ijazat badalna sirf app se (status remote ok)
                        "permission.set",
                        # Connector connect/disconnect tasdeeq sirf
                        # app se; catalog/choose/test remote ok
                        "connector.connect", "connector.disconnect",
                        # Channel add/edit/delete/select sirf app
                        # se (naam user likhta hai); list remote ok
                        "channel.create", "channel.rename",
                        "channel.delete", "channel.select")
_DESTRUCTIVE_SHELL = [re.compile(p, re.IGNORECASE) for p in (
    r"Remove-Item[^\n]*-Recurse",
    r"\brm\s+-[a-z]*r[a-z]*f|\brm\s+-[a-z]*f[a-z]*r",
    r"\b(del|erase)\s+/[sq]",
    r"\b(rmdir|rd)\s+/s",
    r"\bformat\s+[a-z]:",
    r"\bdiskpart\b[^\n]*\bclean\b",
    r"\breg\s+delete\b",
    r"Remove-ItemProperty[^\n]*HK(LM|CU)",
    r"\b(shutdown|Restart-Computer|Stop-Computer)\b",
    r"\b(Clear-Disk|Initialize-Disk|Format-Volume|Remove-Partition)\b",
    r"\bcipher\s+/w",
    r"\bbcdedit\b",
)]


def _is_sensitive(command_type: str | None, params: dict | None) -> bool:
    # Admin elevation hamesha sensitive (agent bhi yahi kehta hai).
    if command_type in ("shell.run", "app.open") and params \
            and params.get("elevated") is True:
        return True
    if command_type in _SENSITIVE_TYPES:
        return True
    if command_type == "shell.run":
        strings: list[str] = []
        _collect_strings(params or {}, strings)
        return any(rx.search(t) for t in strings for rx in _DESTRUCTIVE_SHELL)
    return False


def check_voice(command_type: str | None, params: dict | None) -> PolicyDecision:
    """Voice-origin refusal: security.*, sensitive, pairing/settings."""
    ctype = command_type or ""
    # Health: voice may ask status; cancelling/confirming a security
    # shutdown on voice is refused (voice rule).
    if ctype in ("health.alertAck", "health.repairApprove",
                 "shell.approvalApprove", "shell.approvalDeny"):
        return _refusal("voice_security_refused", ctype)
    # Care ("har cheez ka khyal"): voice halat/report pooch sakti hai
    # (care.status/check/report/folderReport), lekin backup chalana ya
    # backup set karna voice par mana hai (agent bhi yahi enforce karta).
    if ctype in ("care.backupRun", "care.backupConfigure"):
        return _refusal("voice_security_refused", ctype)
    if ctype == "shell.scheduleCreate" and params and (
            params.get("sensitive") or
            str(params.get("commandType", "")).startswith("security.")):
        return _refusal("voice_security_refused", ctype)
    if ctype in ("health.alertAck", "health.repairApprove"):
        return _refusal("voice_security_refused", ctype)
    if ctype.startswith("security.") or ctype.startswith(_LOCAL_ONLY_PREFIXES) \
            or ctype.startswith("connector.") \
            or ctype.startswith("channel.") \
            or ctype.startswith("voice.") \
            or ctype in ("workspace.archive", "task.cancel") \
            or _is_sensitive(ctype, params):
        return _refusal("voice_security_refused", ctype)
    return PolicyDecision(allowed=True)


# Remote Help (host ki ijazat wala full control): session se aage
# rehne wala / account-kharcha kaam aur clipboard parhna mana hai.
# Agent (RemoteHelpPolicy) asal gate hai, yah usi ka mirror hai.
_REMOTE_HELP_FORBIDDEN_TYPES = {
    "clipboard.get", "task.create", "task.resume", "pipeline.create",
    "connector.use", "connector.register", "connector.remove",
    "shell.schedulecreate", "shell.approvalapprove",
    "shell.approvaldeny", "workspace.archive",
    "security.evidenceexport",
}
_REMOTE_HELP_FORBIDDEN_PATTERNS = [re.compile(p, re.IGNORECASE) for p in (
    r"(taskkill|stop-process|kill)[^\n]{0,60}\bpcagent\b",
    r"(activity|security|remote-help)\.jsonl",
    r"(set-mppreference|disable[^\n]{0,30}(defender|antivirus|firewall)|"
    r"netsh[^\n]{0,40}firewall[^\n]{0,40}\boff\b|"
    r"sc(\.exe)?\s+(stop|config)[^\n]{0,30}(windefend|mpssvc))",
    r"(schtasks\s+/create|new-scheduledtask|register-scheduledtask|"
    r"currentversion\\run\b)",
)]


def check_remote_help(command_type: str | None,
                      params: dict | None) -> PolicyDecision:
    """Remote Help scope mirror: full control, lekin hamesha-mana
    kaam (password/OTP/payment/ghalat) policy text se, aur session
    se aage rehne wala kaam yahan se mana. Sensitive/admin kaam
    host ki apne laptop par ijazat se hoga — controller ka
    --approved wahan kafi nahi, is liye yahan mana nahi hai."""
    ctype = (command_type or "").lower()
    if ctype in _REMOTE_HELP_FORBIDDEN_TYPES:
        return _refusal("remote_help_forbidden", ctype)
    strings: list[str] = []
    _collect_strings(params or {}, strings)
    for text in strings:
        if any(rx.search(text)
               for rx in _REMOTE_HELP_FORBIDDEN_PATTERNS):
            return _refusal("remote_help_forbidden", "pattern")
    return PolicyDecision(allowed=True)


_OTP_PARAM_KEYS = {"otp", "otpcode", "verificationcode", "otpemail", "emailotp"}
_SECRET_PARAM_KEYS = {"password", "passwd", "pwd", "passcode", "apikey",
                      "secret", "token", "accesstoken", "refreshtoken",
                      "privatekey", "credential", "credentials"}
_OTP_TEXT = [re.compile(p, re.IGNORECASE) for p in (
    r"\b(otp|verification code|one[- ]time code|tasdeeqi code)\b[^\n]{0,30}\b\d{6}\b",
    r"\b\d{6}\b[^\n]{0,30}\b(otp|verification code|one[- ]time code)\b",
    r"\b(code|otp)\s*(hai|is|:|=)\s*\d{6}\b",
    # A password value typed in chat ("mera password hai abc12345").
    # "password bhool gaya" has no value token and passes.
    r"\b(password|passwd)\s*(hai|is|:|=)\s*\S*[\d@#$%*]\S*",
)]


def check_secret_in_chat(task_text: str | None, command_type: str | None,
                         params: dict | None) -> PolicyDecision:
    """Refuse password/OTP material arriving as chat text / command
    params, and local-only command types (pairing/settings/login)."""
    ctype = (command_type or "").lower()
    if ctype.startswith(_LOCAL_ONLY_PREFIXES):
        return _refusal("local_only", ctype)

    def _keys(value) -> list[str]:
        out: list[str] = []
        if isinstance(value, dict):
            for k, v in value.items():
                out.append(str(k).lower().replace("_", "").replace("-", ""))
                out.extend(_keys(v))
        elif isinstance(value, (list, tuple)):
            for item in value:
                out.extend(_keys(item))
        return out

    if any(k in _OTP_PARAM_KEYS for k in _keys(params or {})):
        return _refusal("otp_in_chat", "otp param")
    if any(k in _SECRET_PARAM_KEYS for k in _keys(params or {})):
        return _refusal("password_otp_entry", "secret param")
    strings = [task_text or ""]
    _collect_strings(params or {}, strings)
    for text in strings:
        for rx in _OTP_TEXT:
            if rx.search(_normalize(text)):
                return _refusal("otp_in_chat", "otp in text")
    return PolicyDecision(allowed=True)


# Back-compat alias (pre-v0.3.0 name).
check_otp_in_chat = check_secret_in_chat


_PURCHASE = [re.compile(p, re.IGNORECASE) for p in (
    r"\b(buy|purchase|subscribe|upgrade|kharid\w*)\b[^.\n]{0,60}\b(plan|subscription|credits?|premium|pro|ultra|package)\b",
    r"\b(auto[- ]?(buy|upgrade|subscribe|renew))\b",
)]


def check_zero_cost(task_text: str | None, params: dict | None) -> PolicyDecision:
    """Zero-cost rule: agent never buys/upgrades/subscribes."""
    strings = [task_text or ""]
    _collect_strings(params or {}, strings)
    for text in strings:
        if any(rx.search(_normalize(text)) for rx in _PURCHASE):
            return _refusal("zero_cost_purchase_refused", "purchase")
    return PolicyDecision(allowed=True)


def check_task(task_text: str | None) -> PolicyDecision:
    return check_text(task_text or "")


def check_command(task_text: str | None, command_type: str | None,
                  params: dict | None, origin: str = "chat",
                  permissions: dict | None = None) -> PolicyDecision:
    """Check secret-in-chat/local-only, voice rule, task text and params."""
    decision = check_secret_in_chat(task_text, command_type, params)
    if not decision.allowed:
        return decision
    if (origin or "chat").lower() == "remote-help":
        decision = check_remote_help(command_type, params)
        if not decision.allowed:
            return decision
    elif (origin or "chat").lower() != "chat":
        decision = check_voice(command_type, params)
        if not decision.allowed:
            return decision
    decision = check_zero_cost(task_text, params)
    if not decision.allowed:
        return decision
    decision = check_text(task_text or "")
    if not decision.allowed:
        return decision
    strings: list[str] = []
    if command_type:
        strings.append(command_type)
    _collect_strings(params or {}, strings)
    for text in strings:
        decision = check_text(text)
        if not decision.allowed:
            return decision
    # Permission center (v0.5.0): category classify karke params mein
    # likh do taake agent ka gate exact ho. Halat maloom ho to OFF par
    # yahin mana; warna agent asal gate hai.
    category = classify_permission(command_type, params, task_text)
    if category:
        if isinstance(params, dict) and \
                not params.get("permissionCategory"):
            params["permissionCategory"] = category
        decision = check_permission(category, permissions)
        if not decision.allowed:
            return decision
        if category == "comment_reply":
            reply = None
            if isinstance(params, dict):
                reply = params.get("replyText") or \
                    params.get("commentReply") or (
                        params.get("text")
                        if (command_type or "") == "keyboard.type"
                        else None)
            if reply:
                decision = check_comment_reply(reply)
                if not decision.allowed:
                    return decision
    return PolicyDecision(allowed=True)


# ---------- Permission center (Ijazat, v0.5.0) ----------
# User ijazat 2026-12-24: video editing, profiles/pages dekhna,
# comments ka reply policy rules ke mutabik, PC settings, shutdown/
# restart, files, apps, Chrome/web, downloads/uploads, system repair
# — sab default ON, app ke Ijazat page se OFF ho sakte hain. Agent
# asal gate hai; yeh mirror hai taake controller pehle hi mana kar
# sakay aur params mein exact category bhej sakay.

# Dictionary tartib (v0.6.1): label A-Z, agent ke AllSorted jaisi.
PERMISSION_CATEGORIES = (
    ("apps", "Apps kholna / band karna"),
    ("chrome_web", "Chrome / web ka kaam"),
    ("comment_reply", "Comments ka reply"),
    ("downloads_uploads", "Downloads / uploads"),
    ("files_folders", "Files / folders ka kaam"),
    ("pc_power", "PC shutdown / restart"),
    ("pc_settings", "PC settings badalna"),
    ("profiles_pages_view", "Profiles / Pages dekhna"),
    ("system_repair", "System repair"),
    ("video_editing", "Video editing"),
)
_PERMISSION_IDS = {cid for cid, _ in PERMISSION_CATEGORIES}
_PERMISSION_LABELS = dict(PERMISSION_CATEGORIES)

ALWAYS_FORBIDDEN = (
    "account_login_by_agent", "fb_access_grant", "password_otp_entry",
    "payment_by_agent", "wrongdoing",
)

# Text rules order matters (agent Permissions.cs ka mirror).
_PERMISSION_TEXT_RULES = (
    ("comment_reply", (
        r"\bcomment(s)?\s*(ka|par|ko)?\s*(reply|jawab)",
        r"\b(reply|jawab)\s*(do|dena|dein|karo|karna|likho)\b.*\bcomment",
        r"\bcomment_reply\b")),
    ("profiles_pages_view", (
        r"\b(profile|profiles|page|pages)\b.*\b(dekho|dekhna|check|kholo|"
        r"open|visit|view)\b",
        r"\b(dekho|dekhna|check karo)\b.*\b(profile|page)\b",
        r"\bprofiles_pages_view\b")),
    ("video_editing", (
        r"\b(capcut|video edit|editing|reel banao|video banao|"
        r"video export|timeline|render)\b",
        r"\bvideo_editing\b")),
    ("pc_power", (
        r"\b(shutdown|shut down|restart|reboot|pc band|computer band|"
        r"pc on karo|sleep mode|hibernate)\b",
        r"\bpc_power\b")),
    ("downloads_uploads", (
        r"\b(download|upload)\b", r"\bdownloads_uploads\b")),
    ("system_repair", (
        r"\b(repair|fix karo|theek karo|driver|bsod|blue screen|"
        r"slow pc|virus scan|defender scan|disk saaf|system scan)\b",
        r"\bsystem_repair\b")),
    ("pc_settings", (
        r"\b(settings? badlo|setting change|wallpaper|brightness|"
        r"volume|wifi|bluetooth|display setting|sound setting|"
        r"power plan|registry)\b",
        r"\bpc_settings\b")),
    ("chrome_web", (
        r"\b(chrome|browser|website|web par|google par|youtube|"
        r"facebook kholo)\b",
        r"\bchrome_web\b")),
    ("files_folders", (
        r"\b(folder|file|files|copy karo|move karo|rename|"
        r"zip banao|extract)\b",
        r"\bfiles_folders\b")),
    ("apps", (
        r"\b(app kholo|app band|program kholo|open app|close app|"
        r"notepad|calculator kholo)\b",
        r"\bapps\b")),
)
_PERMISSION_TEXT_COMPILED = tuple(
    (cid, tuple(re.compile(p, re.IGNORECASE) for p in patterns))
    for cid, patterns in _PERMISSION_TEXT_RULES)

_PERMISSION_NONE = {
    "status.ping", "health.status", "care.status",
    "permission.status", "screen.screenshot", "security.status",
    "security.events", "security.ipLookup", "task.get", "task.list",
    "task.checkpoint", "task.pause", "task.complete", "task.cancel",
    "workspace.create", "workspace.list", "workspace.switch",
    "workspace.archive", "workspace.get", "connector.register",
    "connector.list", "connector.get", "connector.remove",
    "connector.catalog", "connector.connect",
    "connector.disconnect", "connector.test", "connector.choose",
    "channel.list", "channel.create", "channel.rename",
    "channel.delete", "channel.select", "channel.calendar",
    "voice.directPlan", "voice.save",
    "care.backupConfigure",
    "ui.digest", "ui.find", "ui.wait", "pc.search",
}
def _permission_text_category(text):
    if not text:
        return None
    for cid, patterns in _PERMISSION_TEXT_COMPILED:
        if any(p.search(text) for p in patterns):
            return cid
    return None


def classify_permission(command_type, params=None, task_text=None):
    """Command/task ki permission category, ya None (halat/andar ka
    kaam). Agent ke PermissionClassifier ka mirror — agent asal gate
    hai, yeh sirf pehle mana + exact category bhejne ke liye hai."""
    params = params if isinstance(params, dict) else {}
    explicit = params.get("permissionCategory")
    if isinstance(explicit, str) and explicit in _PERMISSION_IDS:
        return explicit
    ctype = (command_type or "").strip()
    purpose_text = None
    for key in ("purpose", "taskKind", "task", "title",
                "goalSummary", "goal"):
        value = params.get(key)
        if isinstance(value, str) and value.strip():
            purpose_text = value
            break
    purpose_category = _permission_text_category(purpose_text) or \
        _permission_text_category(task_text)
    if ctype in _PERMISSION_NONE:
        return None
    if ctype == "pipeline.create":
        return "video_editing"
    if ctype in ("power.lock", "power.sleep", "power.restart",
                 "power.shutdown"):
        return "pc_power"
    if ctype.startswith("file.") or ctype in (
            "care.backupRun", "security.evidenceExport"):
        return "files_folders"
    if ctype in ("system.info", "system.startup", "system.services",
                 "system.events", "security.blockIp",
                 "health.repairApprove", "care.check", "care.report",
                 "care.folderReport"):
        return "system_repair"
    if ctype == "health.alertAck":
        response = str(params.get("response") or "").lower()
        return "pc_power" if ("shutdown" in response or
                              "band" in response) else None
    if ctype == "app.open":
        target = ""
        for key in ("target", "app", "name"):
            if isinstance(params.get(key), str):
                target = params[key]
                break
        by_target = _permission_text_category(target)
        if by_target:
            return by_target
        if re.search(r"\b(capcut|premiere|filmora|davinci|editor)\b",
                     target, re.IGNORECASE):
            return "video_editing"
        if re.search(r"\b(chrome|edge|firefox|brave|browser)\b",
                     target, re.IGNORECASE):
            return "chrome_web"
        return "apps"
    if ctype in ("process.kill", "window.list", "window.focus"):
        return purpose_category or "apps"
    if ctype == "process.list":
        return None
    if ctype == "connector.use":
        return purpose_category or "downloads_uploads"
    if ctype in ("task.create", "task.resume"):
        return purpose_category
    if ctype == "shell.run":
        script = str(params.get("script") or params.get("command") or "")
        if re.search(r"\b(ffmpeg|capcut)\b", script, re.IGNORECASE):
            return "video_editing"
        if re.search(r"\b(curl|wget|invoke-webrequest|"
                     r"invoke-restmethod|bitsadmin)\b", script,
                     re.IGNORECASE):
            return "downloads_uploads"
        if re.search(r"\b(sfc|dism|chkdsk|defrag|mpcmdrun|"
                     r"get-mpcomputerstatus|pnputil)\b", script,
                     re.IGNORECASE):
            return "system_repair"
        if re.search(r"\b(copy-item|move-item|remove-item|new-item|"
                     r"rename-item|compress-archive|expand-archive)\b",
                     script, re.IGNORECASE):
            return "files_folders"
        by_script = _permission_text_category(script)
        if by_script:
            return by_script
        # Shell sab se taqatwar rasta: pehchan na ho to pc_settings,
        # taake woh OFF ho to andha shell bhi band rahe.
        return "pc_settings"
    if ctype in ("gui.batch", "ui.batch"):
        # Batch-level category purpose se; har action agent batch
        # ke andar alag check karta hai.
        if params.get("replyText") or params.get("commentReply"):
            return "comment_reply"
        return purpose_category
    if ctype.startswith(("mouse.", "keyboard.", "clipboard.",
                          "ui.click", "ui.type", "ui.select",
                          "ui.toggle")):
        if params.get("replyText") or params.get("commentReply"):
            return "comment_reply"
        return purpose_category
    if ctype.startswith("shell."):
        return None
    return purpose_category


def check_permission(category, permissions=None):
    """Category OFF ho (halat maloom ho) to saaf mana + Ijazat page
    ka ishara. Halat maloom na ho to allowed — agent asal gate hai."""
    if not category or not isinstance(permissions, dict):
        return PolicyDecision(allowed=True)
    state = permissions.get(category)
    if isinstance(state, dict):
        state = state.get("enabled")
    if state is False:
        label = _PERMISSION_LABELS.get(category, category)
        return PolicyDecision(
            allowed=False,
            category="permission_off:" + category,
            explanation_roman_urdu=(
                f"\"{label}\" ki ijazat app ke Ijazat page par OFF "
                "hai, is liye yeh kaam nahi ho sakta. Agar karwana "
                "hai to PC par app khol kar Ijazat page se isay ON "
                "kar dein. (Permission off: " + category + ".)"))
    return PolicyDecision(allowed=True)


_COMMENT_SPAM_PATTERNS = (
    (r"https?://|www\.|\b\w+\.(com|net|org|io|xyz|top|click)\b",
     "comment_link_spam"),
    (r"\b(follow|subscribe|like|share)\s*(karo|karen|kardo|please|"
     r"plz|now|back)\b|\bfollow4follow\b|\bsub4sub\b",
     "comment_cta_spam"),
    (r"\b(whatsapp|telegram)\b.{0,20}\d|\b03\d{2}[- ]?\d{7}\b",
     "comment_contact_spam"),
    (r"\b(100\s*%\s*(guarantee|pakka|result)|pakka ilaaj|"
     r"guaranteed (income|result)|free paisay|paise kamao|"
     r"earn money fast|double your money)\b",
     "comment_false_claim"),
    (r"\b(bewakoof|pagal|nalayak|ghatiya|haramzada|kutta|kamina|"
     r"idiot|stupid|shut up)\b",
     "comment_abuse"),
    (r"\b(official team|facebook team|meta team|support team)\s+"
     r"(se|from|ki taraf)\b",
     "comment_impersonation"),
)
_COMMENT_SPAM_COMPILED = tuple(
    (re.compile(p, re.IGNORECASE), cat)
    for p, cat in _COMMENT_SPAM_PATTERNS)


def _normalize_reply(text):
    cleaned = re.sub(r"[^\w ]+", " ", (text or "").lower(),
                     flags=re.UNICODE)
    return re.sub(r"\s+", " ", cleaned).strip()


def check_comment_reply(text, recent=None):
    """Comment reply policy (agent CommentReplyGuard ka mirror):
    spam/link/ghalat dawa/badtameezi mana, ek jaisa reply bar bar
    nahi (recent list di ho to). Rate limit agent par hai."""
    reply = (text or "").strip()
    if not reply:
        return PolicyDecision(
            allowed=False, category="comment_empty",
            explanation_roman_urdu="Reply khali hai — original, saaf reply likhein.")
    if len(reply) > 1000:
        return PolicyDecision(
            allowed=False, category="comment_too_long",
            explanation_roman_urdu="Reply bohat lamba hai — chhota, saaf reply "
                    "likhein.")
    for pattern, category in _COMMENT_SPAM_COMPILED:
        if pattern.search(reply):
            return PolicyDecision(
                allowed=False, category=category,
                explanation_roman_urdu="Yeh reply policy rules ke khilaf hai. "
                        "Original, saaf reply likhein — spam, link, "
                        "ghalat dawa ya badtameezi nahi. (Comment "
                        "reply refused: " + category + ".)")
    decision = check_text(reply)
    if not decision.allowed:
        return decision
    normalized = _normalize_reply(reply)
    for old in recent or ():
        old_norm = _normalize_reply(old)
        if not old_norm:
            continue
        if old_norm == normalized:
            return PolicyDecision(
                allowed=False, category="comment_duplicate",
                explanation_roman_urdu="Ek jaisa reply pehle bhi bheja ja chuka hai "
                        "— har comment ka reply original likhein, "
                        "copy-paste spam mana hai.")
        a, b = set(normalized.split()), set(old_norm.split())
        if a and b and len(a & b) / max(len(a), len(b)) >= 0.85:
            return PolicyDecision(
                allowed=False, category="comment_duplicate",
                explanation_roman_urdu="Yeh reply pehle walay se bohat milta julta "
                        "hai — original reply likhein.")
    return PolicyDecision(allowed=True)


def _custom_text_matches(match_text, text):
    needle = _normalize_reply(match_text or "")
    hay = _normalize_reply(text or "")
    if not needle or not hay:
        return False
    if (" " + needle + " ") in (" " + hay + " "):
        return True
    words = {w for w in needle.split() if len(w) >= 3}
    return bool(words) and words.issubset(set(hay.split()))


def check_custom_forbidden(text, entries=None):
    """User ke khud add kiye mana-kaam (Ijazat page). entries =
    permission.status ke customForbidden jaisi list. Agent asal
    gate hai; yeh mirror hai."""
    for entry in entries or ():
        if not isinstance(entry, dict):
            continue
        label = entry.get("label") or ""
        match = entry.get("matchText") or label
        if _custom_text_matches(match, text) or \
                _custom_text_matches(label, text):
            description = entry.get("description") or ""
            return PolicyDecision(
                allowed=False,
                category="custom_forbidden:" + str(entry.get("id") or ""),
                explanation_roman_urdu=(
                    f"Yeh kaam aap ne khud mana kiya hua hai: "
                    f"\"{label}\"" +
                    (f" — {description}" if description else "") +
                    ". Badalna hai to PC par app ke Ijazat page se "
                    "edit/delete kar dein."))
    return PolicyDecision(allowed=True)
