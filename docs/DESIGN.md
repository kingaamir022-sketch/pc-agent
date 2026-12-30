# PC Agent design — v0.2.0

User feedback (2026-12-24): purani UI "bohat buri" thi — button right taraf
katay hue, sab kuch ek lambi list mein, koi logo nahi. v0.2.0 redesign:

## Layout
- **Dark navy sidebar** (gradient) bayein taraf: logo + "PC Agent" + version,
  navigation (Home, Pairing, OTP Session, PC Health, Security, Kaam, Chats,
  Settings, Activity Log), aur neeche hamesha nazar aanay wala bara laal
  **⛔ STOP** + hara **Dobara ON Karo**.
- **Light content** dayein taraf: safed header (section title + Pair/Relay/
  OTP/Agent status chips), update banner, aur har section safed **rounded
  cards** mein. Har card ke andar controls full-width, text center, label
  wrap — kuch bhi right edge se nahi katta.
- Window default 1180×780, minimum 980×660, resizable, DPI-aware
  (100%/125%/150% par layout test `UiLayout` se verified).
- Font: Segoe UI; primary button 50px, STOP 64px — baray aur asaan.

## Logo
Original artwork (koi copyrighted art nahi): neela→teal gradient rounded
square, safed monitor + cursor arrow, hara check badge.
- Vector-drawn in code: `src/PcAgent.App/Logo.cs` (window, tray, header)
- Files: `src/PcAgent.App/Assets/pc-agent.ico` (16–256 multi-size,
  ApplicationIcon + NSIS MUI_ICON), `pc-agent-logo.png` (1024) aur
  512/256/128/64/48/32/16 PNGs.

## Preview
`docs/design-v0.2.0-mockup.png` — PIL se banaya gaya mockup (asal app ka
screenshot nahi), PC Health page dikhata hai.

## Code
- `src/PcAgent.Core/UiLayout.cs` — sections, palette, no-cutoff layout math
  (unit-tested).
- `src/PcAgent.App/Theme.cs` — RoundedButton, CardPanel, ChipLabel,
  NavButton, WrapLabel.
- `src/PcAgent.App/MainForm.cs` — sidebar + sections; saaray puranay
  controls/functions waisay ke waisay wired hain, AgentHost untouched.

## Professional polish (user: "professional ho", 2026-12-24)
- Nav/STOP icons are hand-drawn vector line icons (`src/PcAgent.App/Icons.cs`,
  System.Drawing paths, 1.8px stroke) — no font glyphs/emoji anywhere in the
  UI, so nothing renders as a missing-glyph box. Mockup icons drawn as
  shapes too (`docs/make-mockup.py` regenerates the PNG).
- Type scale: page title 21pt, card title 14pt, body 10.5pt, muted 10pt.
  8px spacing grid, card padding 20, nav item 44px pill + accent bar,
  buttons 48px radius 10, status chips 28px with dot indicator, cards with
  1px border + soft shadow, content bg #F3F5F9, sidebar footer
  "v0.2.0 · Kharcha: 0".

## World-reference patterns (user: "dunya pher mein PC Agent ky degine ko dekho na", 2026-12-24)
Patterns only — no copied art/branding/text from any product.
- **TeamViewer / RustDesk (acha) vs AnyDesk crowded (bura):** Home par sab
  se pehle device identity hero card — logo, PC naam (DESKTOP-...), online
  dot + "Online hai", Pair/Relay/OTP chips, version + Kharcha: 0. Ek saaf
  primary jagah, crowded bilkul nahi.
- **Quick action cards (2x2):** CapCut kholo, Chrome kholo, PC health
  check, Screenshot lo — har ek asal existing local dispatcher command
  chalata hai (`app.open` / `health.status` / `screen.screenshot`, result
  yahin dikhta hai, screenshot preview bhi). Koi jhoota/decorative button
  nahi; STOP mode mein dispatcher mana karega aur wajah dikhegi.
- **ChatGPT / Claude desktop agent:** saaf chat thread (user bubble dayein
  neela, assistant bayein safed), neeche bara rounded composer + Bhejo
  button (Enter = bhejo), message shell chat history mein save hota hai
  jo Muse `shell.chatHistory` se parh sakta hai — brain Muse mein hai,
  app mein jhoota dawa nahi. Kaam ke steps Home par "Abhi kya ho raha hai"
  live step-list mein saade Roman Urdu alfaaz mein (`PlainActivity`, raw
  command naam kabhi nahi), har checkpoint par bara laal STOP.
- **Windows 11 Settings / Linear:** left nav, cards, 8px grid (pehle se).
- Mockup ab Home page dikhata hai (`docs/design-v0.2.0-mockup.png`,
  `docs/make-mockup.py` se regenerate).

## Content-side best design (user: "side waly thek hy lkin isko is side waly sab ko koi best do", 2026-12-24)
Sidebar bilkul waisa hi hai; sirf dayein (content) hissa redesign hua:
- Har page: title ke neeche chhoti subtitle, content column max-width
  880 centered (bohat chaura stretch nahi), har card mein colored icon
  tile + title + subtitle header, 20px padding, card height content ke
  hisaab se — koi khali dead space nahi.
- Button hierarchy: primary (neela solid), secondary (safed + border),
  success (hara), danger (halka laal outline, chhota weight), ghost.
  Inputs 40px, focus accent; checkbox ki jagah drawn toggle switch.
- Health: upar status tiles (Halat / Blue screen / Defender / Firewall,
  rang wala dot + value, asal sensor snapshot se), action buttons
  hierarchy mein (primary + success side-by-side, danger outline neeche),
  settings label+control rows, number inputs chhotay (140px), Save
  primary dayein taraf.
- Security: protection tiles (Firewall/Defender/Real-time ON/OFF rang),
  check primary + evidence secondary, alerts alag card.
- Pairing/OTP: 1-2-3 numbered step cards, bara center code input,
  OTP session tile mein baqi waqt countdown.
- Settings: grouped cards (Connection, Permission, Startup, SMTP),
  label+control rows, Save card primary dayein.
- Kaam: ruke kaam ke task cards progress bar + % ke saath (click se
  select), workspaces/connectors icon-header cards.
- Activity Log: timeline rows (icon + saade alfaaz + waqt) filter chips
  (Sab/Kaam/Security/Health) ke saath, raw log alag chhota card.
- Mockup ab PC Health page dikhata hai (`docs/design-v0.2.0-mockup.png`,
  `docs/make-mockup.py` se regenerate). Tests: C# 107/107 (2 naye UI
  tests), controller 75/75, relay 60/60, app build 0 warnings.

## Har page par design + 9 mockups (user: "koi degine nhi dya hy un mein", 2026-12-24)
Sirf ek page ki jhalak se baaki pages saada lage, is liye:
- **Har page ke upar rang-daar gradient hero banner** (Home par device hero
  card pehle se tha): bara icon tile, page title, subtitle, sajawati gole.
  Har page ka apna rang jora (`UiLayout.PageHeroes`, `Theme.PageHero`).
  Sidebar bilkul waisa hi.
- **Har card ke bayein kinare rang-daar accent patti** (card header icon ke
  rang mein, `CardPanel.Accent`).
- **Pairing aur OTP pages par bhi status tiles** (asal halat se: pair/relay,
  session/baqi waqt/email), Health/Security ki tarah.
- **9 alag mockup tasveerein** `docs/mockups/01-home.png` …
  `09-activity-log.png` (`docs/make-mockups.py` se regenerate hoti hain),
  har page sidebar same + content asal design ke mutabiq, khud dekh kar
  verify ki gayi (koi kata text/tofu/overlap nahi).
- Tests: C# 108/108 (+1 hero test), controller 75/75, relay 60/60,
  app build 0 warnings.

## v0.3.0 — Gmail+password Login, naya logo, recent kaam (2026-12-24)
OTP/SMTP khatam. Sidebar design bilkul waisa hi hai jo user ko pasand
tha; sirf "OTP Session" ki jagah **Login** (person+teer icon) aaya hai.
- **Login page** (`03-login.png`): setup na ho to Gmail + password +
  dobara password setup form; setup ho aur login na ho to Gmail+password
  login form (ghalat koshishon par lockout message + baqi waqt, button
  band); login ho to halat tile (masked Gmail, baqi waqt), Logout,
  "Password badlein" section. Password boxes masked, "Dikhayen" toggle.
  "Password bhool gaye?" reset sakht laal warning + confirm checkbox +
  confirm dialog ke saath: purana login khatam, naya setup hoga, chat
  se reset kabhi nahi hota. Password sirf is PC par app UI mein likha
  jata hai; relay/loopback/chat ko sirf login halat jati hai
  (loggedIn/fresh/maskedEmail/expiry), password/hash kabhi nahi.
- **Chips:** "OTP session khula/band" ki jagah **"Login hai / Login
  nahi"** (header + Home hero).
- **Home:** login na ho to numaya amber banner "Pehle Login page se
  Gmail+password login karein, phir kaam hoga" + Login page button.
  "Abhi kya ho raha hai" ab numaya **"Haal hi mein kiye gaye kaam"**
  hai: aakhri 10 kaam, sab se naya upar, saade alfaaz, waqt, kamyab
  hara / nakaam laal. Activity Log page barqarar hai.
- **Settings:** SMTP card hata diya (Connection/Permission/Startup/Save).
- **STOP:** halat settings mein save hoti hai — restart/update ke baad
  bhi STOP rahega, khud ON kabhi nahi hoga. STOP par login logout +
  chal raha kaam pause.
- **Logo:** 5 premium options `docs/logo-options/` mein hain
  (1: orb + "A", 2: robot sar, 3: shield + bijli, 4: glass AI orb +
  orbit rings, 5: sunehra "A"). **User ne option 4 chuna hai**
  (2026-12-24). `Logo.cs` vector drawing usi style mein hai (glass
  orb, safed core, do orbit rings, cyan/banafshi node); Assets
  `pc-agent.ico` (16/24/32/48/64/128/256) aur PNGs
  (16/32/48/64/128/256/512/logo 1024) option-4 se regenerate hue,
  installer icon path waisa hi hai.
- **Mockups:** 9 tasveerein regenerate (`docs/make-mockups.py`),
  `03-otp.png` ki jagah `03-login.png`, Home par recent kaam + naya
  logo, Settings mein SMTP nahi. Khud dekh kar verify: koi kata
  text/tofu/overlap nahi.

## v0.3.2 responsive auto-fit (2026-12-24)
User: "isi pc par nhi koi bi screen ho auto screen ky mutabik set ho jay".
- Chhoti window (1366x768, 1280x720, aadhi-screen snap): icon-only
  sidebar (76 logical, label tooltip + accessible name mein), content
  ek column, status tiles 2x2, form label upar/control neeche, header
  chips chhupay, scroll sirf content mein, kuch kata/overlap nahi.
- Darmiyani (1600x900, 1920x1080 100/125/150%): poora sidebar labels
  ke saath, content full width.
- Bari/ultrawide (2560, 3440+): content 1280 logical cap par centered.
- Resize/maximize/restore/doosri screen (DPI change) par live adjust;
  window screen ke working area se bari kabhi nahi khulti; minimum
  620x540 physical taake aadhi-snap bhi chale. Font body >=10pt,
  custom-paint controls (nav/tiles/chips/switch) DPI-scaled metrics.
- Layout math `UiLayout.ResponsiveFor` mein hai, tests har
  size/scaling matrix par pin karte hain.

## v0.4.0 — Khyal page ("har cheez ka khyal", 2026-12-24)
Sidebar mein PC Health ke baad **Khyal** page aaya hai (shield+heart
icon, hero gradient teal→green `#0F766E`→`#15803D`, subtitle "Har
cheez ka khyal — halat, backup aur rozana report"). Sidebar ka baaki
design bilkul waisa hi hai.
- **Score card** sab se upar: bara score (0–100) + alfaaz mein halat
  ("Bohat achi halat" waghera), aakhri halka/gehra check ka waqt,
  "Abhi check karo" aur "Gehra check" buttons. Score maloom na ho to
  number ki jagah saaf "Maloom nahi" — jhoota score kabhi nahi.
- **Tiles grid:** har cheez ek tile (temperature, disk, RAM/CPU,
  battery, Defender/Firewall, Windows Update, drivers, startup bojh,
  internet, crashes, disk safai, backup, kaam ki hifazat) — icon,
  label, value, aur status rang: hara = theek, amber = dhyan dein,
  laal = masla hai, slate/grey = **maloom nahi** (data nahi mila,
  andaza nahi). Tile par wajah aur "aap ko kya karna hai" saade
  Roman Urdu alfaaz mein.
- **Backup card:** set na ho to saaf likha aata hai ke agent khud se
  copy shuru nahi karegi; folder + jagah + schedule (rozana/hafta)
  yahin local UI se chuna jata hai (remote/chat/voice se kabhi
  nahi), "Abhi backup chalao" button, aakhri backup ka waqt/nateeja.
  Documents/Desktop size report bhi isi card mein.
- **Rozana report card:** subah wali "PC ka khyal" report ka text,
  agent ne khud kya solve kiya us ki list, aur approval queue mein
  pare kaam.
- **STOP par** page par saaf note: auto khyal-check band hai, sirf
  halat dikhti hai; dobara ON karne par khyal phir shuru hoga.
- Mockup: `docs/mockups/10-khyal.png` (`docs/make-mockups.py` se
  regenerate hoti hai, sidebar mein Khyal selected; baaki 9 mockups
  ke sidebar mein bhi Khyal item aa gaya hai taake sab ek jaisi
  rahen). Khud dekh kar verify: koi kata text/tofu/overlap nahi,
  ek maloom-nahi tile bhi dikhai gayi hai.

## v0.4.1 — paint/clipping fix (user video, 150% scaling)
Font pt mein DPI se barhta tha lekin control bounds logical reh
jate thay, har title/label neeche se kata, brand "PC" tak simta.
Ab AutoScale band, Load par poora control tree DeviceDpi se
manually scale hota hai, har text control ki height font
line-height + padding se banti hai (`UiLayout.TextHeights`,
100/125/150/175% par test), page switch par double-buffer +
poora invalidate (ghost/overlap khatam), STOP mode mein STOP
button saaf gray disabled.

## v0.5.0 — Ijazat page + startup speed (2026-12-24)

Sidebar mein Khyal ke baad **Ijazat** page (toggle-switch icon,
violet→blue hero): intro card, 10 category toggles Roman Urdu
tafseel ke saath (default sab ON), "Meri apni ijazatein" aur "Mere
apne mana-kaam" add/edit/delete cards, neeche hamesha-mana card
toggle ke baghair. Mockup `docs/mockups/11-ijazat.png`.
Startup: splash pehle foran, sirf Home pehle banta hai baaki pages
lazy, relay health check ka intezar nahi karta, doosri double-click
par maujooda window saamne, timing `startup.log` mein.

## v0.5.1 — complete video-analysis fix (2026-12-24)

User video (v0.5.0, 1920x1080, 150%) frame-by-frame: page click par
header purana, nav selection dair se, content safed/gray khali dabay,
kai second baad page, purana+neya overlap. Fix: saaray pages splash
ke baad background mein ek-ek karke pehle se tayyar
(`UiLayout.PrebuildOrder`, Ijazat/Khyal pehle); click par nav
selection + header foran paint, purana page saaf dikhta rehta hai
jab tak naya tayyar na ho, phir data+layout ke baad visibility ek
saath badal kar usi frame mein poora paint — beech ki khali/overlap
halat kabhi nazar nahi. Refresh sirf maujooda page ka, lists sirf
data badle par, activity log ki sirf aakhri lines parhi jati hain.
Card heading/subtitle aur step header WrapLabel (height font se),
har custom control ki preferred height scaled, tile value khali/"—"
ki jagah saaf "Maloom nahi", Khyal score AutoSize. Sidebar fit
hisaab (`UiLayout.SidebarFit`): 11 nav items 1080p par har scaling
(100–175%) bina scroll fit, STOP/ON alag saaf. Home hamesha upar se
khulta hai, recent work mein asal kaam ka naam (task title/app naam,
script kabhi nahi), duplicate rows jama count ke saath, security
alerts Roman Urdu khulasa, purani health seed maujooda rule se
badli, dropdown/number/password placeholder fit.

## v0.5.2 — urgent startup crash fix (2026-12-25)

User: double-click par icon aata hai phir kuch second baad hat jata
hai, app khulti hi nahi. Fix: global exception handlers (UI thread,
AppDomain, background tasks) — koi exception khamoshi se app na
giraye, tafseel `startup.log` + `crash.log` mein, saaf Roman Urdu
message "Dobara kholo / Dobara koshish" buttons ke saath. Splash ke
baad main window ka watchdog (20s): window nazar na aaye to pehle
saamne lane ki koshish, phir error + safe-mode restart. Pichli launch
crash hui ho ya window nazar aane se pehle band ho gayi ho to agli
launch safe mode: sirf Home, prebuild/care/health/security/update
band. Har prebuild page alag mehfooz (fail ho to rollback, click par
dobara try, baaki app chalti rahe). Doosri double-click tray mein
chhupi window ko bhi lazmi saamne laye; window abhi bani na ho to
darkhwast yaad rahe.

## v0.5.3 — startup asal wajah fix (2026-12-25)

"Dobara kholo" dabane par bhi kuch nahi aya: crash Home/window se
pehle (host banne mein) ya restart path mein tha, aur restart copy
purani copy ke band na honay par khamoshi se mar sakti thi. Ab har
startup step startup.log mein likha jata hai (aakhri step = crash ki
jagah), crash dialog mein asal wajah ki ek saaf line aati hai
(secret/email/path baghair), kharab settings/login/activity/DPAPI
files .bak mein mehfooz karke app default se khulti hai (login
dobara setup mangta hai), DPAPI save fail par jhooti kamyabi nahi,
logo/icon/font fail par fallback, Home fail par saada window, aur
restart fail ho to dialog wajah ke saath wahin rehta hai.

Poora audit (user order: har problem find+solve, phir hi update):
asal startup wajah MainForm mein tray bannay se pehle RefreshUi ka
_tray.Text tha (har launch NullReference). Saath: SaveSettings sirf
bane page ki values, screenshot bitmap copy, RefreshUi mehfooz,
MessageBox owner, timers band, Windows shutdown cancel nahi, paint
font cache, relay connect/auth/send hadd + queue hadd + burned code
clear, loopback port retry + body streaming cap + handler hadd,
store lock par quarantine nahi + save-fail par cache jhoota nahi,
settings null entry par STOP barqarar, replay MAC ke baad, health
countdown asal waqt se, kharab date/schedule/workspace mehfooz,
login iterations hadd, update installer MZ/size/https check, boot
deadline, clipboard/drag/power/ShellRunner hadd.

## v0.6.0 — rendering architecture fix (2026-12-25)

User video (v0.5.3): app khul gayi, lekin page switch/scroll par
screen phir kharab — khali safed dabay kai second, purana page
jhalakta, scroll par lafz dohre/smear ("Kul halat" bar bar),
header title overlap, Khyal/Ijazat 15+ second khali, lists overlap.
Wajah: saaray 11 pages ek hi host mein hidden pare thay, har
layout/paint un sab ko chhoota tha; refresh timer har 3 second
bina tabdeeli ke bhi har page ke label/tile/list dobara likhta
tha; container aur custom control transparent thay, scroll par
parent-paint smear karta tha; switch se pehle bhaari RefreshUi
chalta tha.

Naya tareeqa: host mein ek waqt mein SIRF ek page (baaki cache
mein, host se bahar, dispose nahi, scroll jagah yaad). Switch ek
hi SuspendLayout mein atomic hai — nav selection, header
title/subtitle (ek hi label), purana page remove, naya add — sab
ek saath, paint aakhir mein ek dafa, beech ki khali/overlap halat
kabhi nazar nahi. Page data prebuild mein pehle se tayyar hota
hai, is liye Khyal/Ijazat bhi click par foran poora page dikhate
hain. Switch ke dauran refresh band rehta hai, baad mein ek
deferred refresh sirf badli hui values likhta hai; event refresh
coalesce hota hai aur refresh sirf maujooda page tak mehdood hai.
Scroll walay panel (page, chat thread, nav) WS_EX_COMPOSITED
hain; har custom control Opaque hai aur apna background khud
bharta hai; card/page container opaque hain (transparent sirf
sidebar/hero gradient ke upar walay label reh gaye). DPI badle
to cache walay pages bhi scale hote hain.


## v0.6.1 — Dictionary tartib (har ek word)

User (2026-12-25): app theek ho gaya, ab text ki tartib dictionary
ke mutabiq — Urdu, English, jab bhi jaise bhi, har ek word.
`DictionaryOrder` comparer har naam/label/option list par lagta
hai: English/Roman Urdu A-Z case-insensitive, Urdu script
haroof-e-tahajji (آ ا ب پ ت ٹ ث ج چ ح خ د ڈ ذ ر ڑ ز ژ س ش ص ض
ط ظ ع غ ف ق ک گ ل م ن ں و ہ ھ ء ی ے), number walay naam
natural order (2 pehle, 10 baad; Urdu hindsey bhi). Mixed list:
number, phir English/Roman, phir Urdu script.

Lagaya: Ijazat categories + hamesha-mana + custom ijazat/mana,
Kaam (ruke kaam, workspaces, connectors), Chats (main pehle,
phir naam), goals, memory, tiles (Health/Khyal/Security/Pairing/
Login), log filters, quick actions, tray menu, backup folders +
schedule dropdown, settings dropdowns, file list (folder pehle,
naam dictionary). Waqt wali lists (recent work, activity,
alerts, approvals, schedules) waqt ki tartib mein hain; ek hi
waqt walay naam dictionary tartib mein. Sidebar nav kaam ki
ahmiyat se hai (Home pehle) — jaan boojh kar nahi badli, warna
roz ka kaam dhoondhna mushkil ho jata.

## v0.6.2 — Rabta stability

Live test (2026-12-25): login/permissions/system.info/folder theek,
lekin device bar bar offline/online, screenshot 5 koshishon mein
nahi aya. Wajah: relay ping ka pong jawab hi nahi deta tha, is liye
mara hua (half-open) rabta app ko online lagta rehta aur relay ko
offline; offline command phenk diya jata tha; bari reply ki 20s
send-hadd slow uplink par socket gira deti thi; controller ki POST
retry duplicate_command ko device_offline samajh leti thi.

Fix: relay pong + result_ack deta hai; app 5s ping, 20s jawab na
aye to khud reconnect; result ack tak sambhala, reconnect par
dobara; offline command relay par 60s queue, reconnect par
pohanchta hai; khamosh socket online nahi dikhta; doosri copy jagah
le (4000) to 20s ruk kar takrao band; screenshot cap 500 KiB;
controller command se pehle online honay ka intezar karta hai aur
duplicate par result poll karta hai.

## v0.6.3 — Update check 403

GitHub API 403 (rate-limit) par update check fail ho jata tha. Ab
check aur download dono par sahi User-Agent + Accept headers hain,
aur API rukay (403/429) to github.com release page ke redirect se
version parh kar installer ka pata ban jata hai — API quota wahan
nahi lagta. Dono ruk jayen to saaf Roman Urdu paigham: rate-limit
hai, thodi dair baad dobara koshish karein.

## v0.6.4 — Speed (gui.batch)

User: "buht hi slow kam karta hy, itni dar mein to 5 videos bn jani
thi" — har GUI qadam alag command + screenshot check tha, har
round-trip mein waqt lagta tha.

Fix: `gui.batch` ek command mein 1-50 actions (click/type/hotkey/
wait/screenshot) tartib se, ek hi reply; screenshot `fast` option
(960/q55) aur region; batch screenshot default fast; controller
`gui-batch` helper + builders, batch ka aakhri screenshot file mein
save. mouse.click x/y ke saath pehle se move+click ek command tha,
pin kar diya. Har action par STOP/policy/Ijazat/custom mana/comment
policy/voice check barqarar — beech mein STOP dabay to baqi actions
nahi chalte, partial reply mein completed/total + wajah ati hai.

## v0.6.7 — Connectors page

User: "Muse ki tarha connectors add karo — cloud AI (Claude),
ChatGPT, Canva, jo jo video poori karne mein madad de sab. Jo
cheez jis maqsad ke liye connect ho woh kaam wahi se."

Sidebar mein naya **Connectors** page (12 nav items, sidebar fit
12 par bhi bina scroll). Har catalog platform ka card dictionary
tartib mein: Canva, CapCut, ChatGPT, Claude (Cloud AI),
ElevenLabs, Facebook, Gemini, Google Drive, Ideogram, Leonardo,
Pexels, Pixabay, Suno, Udio, YouTube. Card par maqsad (script/
thumbnail/voice/music/stock/upload), free ya paid saaf alfaaz
mein, halat (connect hai/nahi + aakhri test), **Connect Karo**
(browser khulta hai, login user khud — agent password/OTP kabhi
nahi dalti), **Login Ho Gaya — Tasdeeq Karo**, **Test Karo** aur
**Disconnect**. Koi secret plain store nahi; registry mein sirf
label, masked account aur halat. Zero-budget default: free
pehle, paid/credits par kharch se pehle approval.

Pipeline routing: script/title/description prompts Claude se,
thumbnail ChatGPT se (locked rule barqarar), design Canva,
voice ElevenLabs, music Suno/Udio, stock Pexels/Pixabay, edit
CapCut, upload YouTube/Facebook, save Google Drive. Pipeline
11 steps: stock, music aur upload/save steps jud gaye.
Mockup: `docs/mockups/12-connectors.png`.

## v0.6.8 — Mukammal video workflow pipeline

User tartib lock: (1) title search pehle, title analyze tools se
check, phir cloud AI (Claude) — cloud OK kare to script ki taraf;
(2) script bhi isi tarha analyze tools, final cloud AI
title/script; (3) sab galtiyan set hon to cloud se har cheez ke
prompts (video clips ke, thumbnail ke); (4) har prompt wahan
bhejo jahan banna hai — clips prompts tartib se clip generator
ko, thumbnail prompt ChatGPT ko; (5) clips/thumbnail ban jayen
to agent clips folder bana kar save kare, CapCut on karke script
ke mutabiq editing (animation/effect sab); (6) video ban jaye
to Muse ko bheje / Aamir jis jagah save select kare wahan
(Drive/PC folder/YouTube/Facebook chunna).

Pipeline 16 steps isi tartib mein; har step ka connector maqsad
+ source + halat checkpoint mein. Approval gates step par hi
hain: `title-ok`, `script-ok`, `paid-approval` (clips/music/
voice — kharcha pehle dikhao), `destination-choice`. Gate wala
step `gateApproved` ke baghair complete nahi hota, voice se
gate approve nahi hota, agla gate `pendingApproval` mein saaf
dikhta hai. Analyze steps source `analyze-tools`, final
title/script/prompts sirf Claude, thumbnail sirf ChatGPT
(locked rules barqarar). Save destination pehle select ho sakti
hai (`saveDestination`), warna destination step par Aamir
select karega. Checkpoint resume wahin se, done steps dobara
nahi.

## v0.6.9 — Muse-jaisa design (user: "pc agent ko same apni trha design do")

Maujooda kaam/features wahi, sirf design badla (patterns only, koi
copied art/branding nahi):
- **Halki cream satah** `#FAF9F5`, card `#FFFEFB`, naram border
  `#E6E1D5`, garam ink `#1F1E1B`, muted `#6B675E`, terracotta
  accent `#C15F3C` (primary button, icon tile, selected nav patti).
- **Halka sidebar** `#F0EEE6 → #E9E6DA` (dark navy khatam): saaf
  list icons ke saath, selected item safed gol pill + naram border
  + terracotta patti, hover halki cream. Brand/hint ink/muted.
  STOP laal bara waisa hi, Dobara ON safed + hara text.
- **Gol konay + naram saaye**: card radius 18, button 14, bubble
  18; card/hero par halka saaya, rang-daar accent patti aur
  gradient hero banner khatam — har page ka hero ab halka soft
  card hai (terracotta icon tile, ink title, muted subtitle).
  Home device hero bhi halka card hai.
- **Chat bubbles Muse-jaisay**: user naram cream `#EDE9DF`
  dayein, assistant safed + border bayein, dono ink text.
  Chips soft (hara/laal/gray), filter chip active ink-dark,
  toggle ON terracotta, button hierarchy wahi (primary
  terracotta, secondary safed+border, success hara, danger
  halka laal outline, ghost).
- **Auto-fit waisa hi**: responsive sidebar (full/icon-only),
  content cap centered, paint metrics DPI se — 150% scaling par
  kuch kata/overlap nahi (tests pin). Header bhi cream satah.
- **Previews pehle**: har page ki tasveer
  `docs/mockups/design-v069/01-home.png` … `12-activity-log.png`
  (`docs/make-design-v069-mockups.py` se regenerate), user
  approve kare to design final; code mein wahi palette/layout
  hai jo previews mein hai.

## v0.7.0 — Same-to-same Muse shell (user: "same to same sab kuch apni trha design do")

Features wahi, sirf design/layout Muse app jaisa:
- **Bayein halki sidebar**: upar chhota logo + "PC Agent", us ke
  neeche gol **+ New chat** button (asal nayi chat banata hai),
  phir nav list tartib se (selected = halki cream pill, koi
  terracotta patti nahi), STOP/Dobara ON, sab se neeche
  **profile row** (gol avatar + masked Gmail, click = Settings).
- **Darmiyan**: upar halka header (15pt title + subtitle, dayein
  status chips, naram line), cream satah par Muse walay gol
  cards/list har page par.
- **Chat**: bari thread (user bubble halki cream dayein, assistant
  safed + border bayein), neeche **gol composer box** — andar
  **+** button (file ka rasta message mein), likhne ki jagah,
  gol terracotta send button. Enter = bhejo.
- **Auto-fit**: SidebarFit budget mein New chat + profile row
  shamil; 1920x1080 100/150/175% par 12 nav sab fit, kuch kata
  nahi (test pin). Icon-only sidebar par New chat sirf "+",
  profile row chhupa.
- **Previews**: `docs/mockups/design-v070/01-home.png` …
  `12-activity-log.png` (`docs/make-design-v070-mockups.py`).

## v0.7.1 — Floating assistant (user: "jasy facebook mein assistant show hota hy wasy hi mery pc par aye")

Facebook chat-head jaisa assistant, Muse design mein:
- **Gol button** screen ke konay par hamesha upar (TopMost),
  default neeche-dayein. **Drag** se jagah badle, jagah settings
  mein yaad rahe (monitor badle to screen ke andar clamp).
  Halat ka nishan: tayyar hara, login baqi peela, **STOP laal
  kinara + laal nishan**.
- **Click** par chhoti Muse-jaisi **chat panel** button ke paas
  khulti hai: logo + naam, status chip, × band, chat bubbles,
  hint line, **gol composer** (kaam likhein, Enter = bhejo),
  neeche **App kholo + STOP** row. Panel band = wapas gol
  button apni jagah par. Panel header drag se panel hilta hai.
- **Right-click menu**: App kholo, Assistant chhupao, STOP
  (STOP halat mein "Dobara ON Karo" — sirf is PC se). Dikhana
  tray menu "Assistant dikhao/chhupao" aur Settings toggle se.
- **Settings** mein "Floating Assistant" card: on/off toggle
  foran asar karta hai, default ON.
- **Login/STOP rules wahi**: login na ho to panel login page ki
  taraf ishara karta hai ("Login page kholo" button) aur kaam
  bhejna band; STOP par kaam band, Dobara ON ke baad bhi login
  lazmi. Message main chat mein save hota hai.
- **Auto-fit**: har size DeviceDpi se scale (150% par kuch kata
  nahi), panel chhoti screen par screen ke hisaab se chhoti,
  thread scroll hota hai. Pure hisaab `FloatingAssistant`
  (Core) mein test pin hai.
- **Preview**: `docs/mockups/floating-v071.png`
  (`docs/make-floating-v071-mockup.py`).

## v0.7.2 — Channel-wise connectors + channel folder

User order: "har alg channel ky liye alg cloud connect rkhna hy,
wohn channel ka name likhna hoga taky kabi kisi galt sy kuch na
liya jay — yah sab connectors mein hona chahiya" + "jo videos
jis channel ki hain, save Google Drive ho ya PC, har channel ke
naam se folder auto bane aur videos usi folder mein save hon."

- **Connectors page** ke upar **Channel card**: channel ka naam
  likho, **Naya Channel Banao / Naam Badlo / Channel Delete**,
  dropdown se channel chuno (dictionary tartib). Chuna hua
  channel saaf likha ata hai; neeche sab connector cards usi
  channel ke hain, halat mein channel naam + masked account
  label dikhta hai. Har card par account label likhne ki jagah.
- **Bina channel kuch nahi**: connect/tasdeeq/test/choose/use/
  pipeline se pehle channel lazmi (`channel_required` rok).
  Doosre channel ka connector manga jaye to `channel_mismatch`
  rok — galti se doosre channel se kuch nahi liya jata. Task
  bound ho to usi task ka channel lazmi hai.
- **Channel folder**: pipeline par PC par workspace ke andar
  channel naam ka folder + `clips` auto banta aur verify hota
  hai; destination Drive/PC ho to wahan bhi channel naam ka
  folder auto bana kar verify, outputPath usi folder ka lazmi
  — galat channel folder mein save checkpoint par rok hai.
- Channel add/edit/delete/select **sirf app se** (local-only),
  `channel.list` remote; voice par channel/connector mana.
  Login agent kabhi nahi dalti.
- **Preview**: `docs/mockups/channels-v072.png`
  (`docs/make-channels-v072-mockup.py`).

## v0.7.3 — Channel best + folder tartib + schedule calendar

User: "ok thek hy lakin ur best karo isy" + folder tartib order.

- **Avatar**: har channel ka gol rang-daar avatar, naam ka pehla
  harf, rang naam se pakka (Core `ChannelRules.Avatar*`, 8 naram
  rang). Connectors channel cards, Home card aur floating panel
  par wahi avatar.
- **Search + cards**: Connectors Channel card mein search box
  (naam ka hissa, dictionary tartib filter) aur har channel ka
  card — avatar, naam, counts (connectors connect/total, videos,
  mukammal, aakhri kaam), folder naam, "Yeh Channel Chunein"
  button; chuna hua channel naram rang se saaf.
- **Home + floating**: maujooda channel avatar/naam/counts ke
  saath, dropdown se wahin badla ja sakta hai. Doosre channel
  par chalta/ruka kaam ho to badalne se pehle warning dialog.
- **Warning gate**: pipeline ka channel app mein chune channel
  se alag ho to `channel_confirm_required` saaf warning —
  tasdeeq (`confirmChannel`) ke baghair kaam shuru nahi.
  (Connectors page dropdown bug bhi theek: pehle dropdown
  badalne se asal channel nahi badalta tha.)
- **Folder tartib**: `Channel Naam/yyyy-MM-dd/` tarikh folder;
  andar video + script.txt/title.txt/caption.txt/thumbnail.jpg
  + `clips/`. Drive/PC dono par yahi; galat channel/tarikh
  folder mein save checkpoint par rok. Folder naam+count verify
  PC (gin kar) aur Drive (naam+count) dono ke liye.
- **Schedule**: pehli upload aaj (PKT) + 15 din, production
  upload − 10 din. Pipeline upload tarikh na di jaye to channel
  ki agli khali tarikh auto (ek din, ek channel, ek video);
  di jaye to pehli upload se pehle mana. 4+ channels: ek
  production din sab ki us din wali videos.
- **Calendar**: Connectors page "Upload calendar" card +
  `channel.calendar` command — tarikh ke hisaab se sab channels
  (dictionary tartib), tayyar/baqi gintee, production din plan.
- **Voice connector AnyVoiceLab** (user source
  anyvoicelab.com/long-form-text-to-speech-converter): catalog
  mein pehla (dictionary tartib), free long-form 50K, no login.
  Har channel ki apni voice select (AnyVoiceLab free /
  ElevenLabs paid option + voice naam) channel card par save;
  pipeline voice step usi platform/voice se. Terms note har
  jagah saaf (check 2026-12-26, site FAQ/payment plans): Free
  plan commercial use mana, monetization ke liye Premium
  lazmi — jhoota free-commercial dawa kahin nahi.
- **Preview**: `docs/mockups/channels-v073.png`
  (`docs/make-channels-v073-mockup.py`).

## v0.7.4 — Direct voice system

User: AnyVoiceLab page par direct voice banane jaye; har
channel alag Gmail/profile; 50,000 characters jitni voice,
video script ke mutabiq utni bari; clips mein voice nahi,
voice+clips CapCut mein set.

- **Button**: Connectors channel card mein script box
  (characters/hisse/takreeban duration label) +
  "Voice Banao — Direct Page" (mic icon) — channel lazmi,
  channel ke AnyVoiceLab account label (masked) note ke
  saath direct page khulta hai, script ka agla hissa
  clipboard mein copy (50,000 se zyada = hisso mein, har
  click agla hissa, script badle to pehle hisse se).
  Login agent kabhi nahi dalti.
- **Core `DirectVoice`**: URL, 50,000 hadd, script hisse
  (paragraph/jumla/lafz hadd), takreeban minutes
  (833 characters/minute, site ka 50K=1 ghanta), plan
  (channel/Gmail note, voice naam, video duration note,
  voice.mp3 jagah, clips-bina-voice note, CapCut tartib,
  terms note), `SaveVoiceFile`/`VerifyVoiceFile`
  (channel/tarikh folder, galat folder `channel_mismatch`
  rok, overwrite bina tasdeeq rok, khali/ghalat file rok).
- **Commands**: `voice.directPlan {channel, script?,
  uploadDate?, includeChunks?}` aur `voice.save {channel,
  sourcePath, destinationRoot, uploadDate?, overwrite?}`;
  voice-origin par mana (connector/channel jaisa).
  Controller: `voice-plan`, `voice-save`.
- **Pipeline**: clips step mein saaf "clips mein voice
  NAHI"; voice step direct page/button/clipboard/hisse/
  voice.mp3; assembly step voice track pehle, clips voice
  ke hisaab se trim/sync + mute, animation/effects, export
  duration voice ke barabar verify.
- **Preview**: `docs/mockups/voice-v074.png`
  (`docs/make-voice-v074-mockup.py`).

## v0.7.5 live health + Editing Mode

- **Home live strip**: hero ke baad "PC ki live halat" card —
  CPU/RAM/disk khali/GPU/temperature har 3 second, CPU/RAM/GPU
  sparkline graph, load level par rang (normal hara, dhyan
  peela, zyada laal). Sensor na mile to "—/maloom nahi".
- **Editing Mode halat** usi card mein saade alfaaz mein (kya
  band kiya, kyun, kab wapas on hoga) + "Band ki hui cheezein
  wapas on karo" button.
- **Settings**: Editing Mode card — on/off toggle, load ki
  hadd % (50–98), mehfooz list (har line ek process naam;
  NeverClose entries save par saaf ho jati hain).
- **Core `LiveHealth.cs`**: sample/history/sparkline/load
  level + `EditingMode` planner (mehfooz list, NeverClose,
  khuli window rok, lagaataar load, editing khatam/load
  normal par restart). Windows layer: Win32 CPU/RAM/disk,
  PDH GPU, WMI temperature 60s cache.
- **Preview**: `docs/mockups/health-v075.png`
  (`docs/make-health-v075-mockup.py`).

## v0.8.1 screenshot kata-text fix

- User screenshot (1920x1080 150% maximized): Activity Log
  aadha kata, PC Health hero subtitle + tiles ka text neeche
  kata, floating orb content par charha.
- Wajah 1: `SidebarFit` navHost top padding aur bottom
  margins nahi ginta tha, aur test client height 1080 leta
  tha jabke asal maximized client ~1040px hai. Ab har margin/
  padding hisaab mein hai; tang height par brand/search/
  bottom chhote, 12 nav hamesha bina scroll fit, chats list
  nav ke neeche scroll (Muse sidebar).
- Wajah 2: host se bahar cache page ke controls ka
  `DeviceDpi` 96 milta tha, preferred height logical reh
  jati thi. `Theme.AppScale` detached control ko asal app
  scale deta hai; `ScaleControl` ab Dock Fill ki height bhi
  scale karta hai; `RoundedButton` preferred height DPI par.
- Floating orb 64 -> 56, margin 24 -> 18; har page ke neeche
  `ContentBottomSafePadding` (92) taake aakhri card/button
  orb ke neeche na dhake.

## v0.8.0 same-to-same Muse

- User: "har button har feature har chat setting har ek chize
  same to same apni trha set karo ur design do".
- **Sidebar**: brand, + New chat, Chats search (live filter,
  Enter pehli match kholta hai), 12 nav, "Chats" heading +
  chat rows (`SidebarChatRow`, main pehle phir dictionary,
  selected cream pill, right-click rename/archive), STOP,
  profile row. `SidebarFit` search ko budget mein rakhta hai —
  1080p 100/150/175% par nav kata nahi; tang height/compact
  par search+rows chhup jate hain, nav hamesha fit.
- **Chat**: gol composer, bubbles, har message par Copy,
  user message par Edit (composer mein wapas; purana message
  history mein rehta hai). Chats card: naam badlo/archive
  button asal kaam karte hain.
- **Settings**: Muse-jaisi rows (`SettingRow`: naam+tafseel
  bayein, control dayein, naram divider) — Connection,
  Permission, General, Editing Mode, About group cards;
  page-link button asal page kholte hain, toggle sirf switch.
- Dead-button audit: har button ka Click handler maujood hai.
- Preview: `docs/mockups/design-v080/` (12 pages,
  `docs/make-design-v080-mockups.py`).

## v0.7.6 live health best design

- User ne v0.7.5 preview ko "ajeeb" kaha (ek laal line, uljha
  graph) — Home live health dobara best design mein: **har
  cheez ka apna gol card** (CPU/RAM/Disk khali/GPU/Temperature),
  icon tile + naam + halat dot, **bara number**, tafseel, aur
  har card mein **apna chhota graph** (naram bhara + saaf line).
- Rang sirf usi card ki halat par (`LiveHealth.MetricState`:
  normal hara, dhyan peela, zyada laal, maloom nahi gray);
  number hamesha ink. Disk khali kam / temperature zyada apne
  hisaab se warn/bad.
- Cards ki tartib responsive (`UiLayout.LiveMetricColumns`):
  bari screen paanchon ek row, darmiyani 3+2, tang 2, bohat
  tang 1 — 150% scaling par kuch kata/overlap nahi.
- Editing Mode band ki hui cheezein text blob ki jagah **saaf
  rows** (`ClosedAppRow`): pause icon, naam, wajah, "band hai"
  chip; sirf tabdeeli par dobara banti hain.
- Preview: `docs/mockups/health-v076.png`
  (`docs/make-health-v076-mockup.py`).

- **Wake schedule (v0.7.6, user order)**: battery khatam +
  charger nahi, ya CPU had se zyada garam = sirf tab zyada
  khatra, mehfooz band. Band honay se **pehle** wake schedule:
  battery par wake-check timer + charger lagte hi on ke liye
  BIOS Wake-on-AC note; garmi par cooldown (default 30 minute)
  ke baad wake timer. Wake set ho to **hibernate** (timer isi
  se jagata hai), warna shutdown + saaf BIOS RTC note —
  jhoota dawa nahi. Checkpoint pehle, resume wahin step se,
  done steps repeat nahi. Wake halat health doc/status/boot
  payload mein save.

## v0.9.0 Muse web layout same-to-same

- User screenshots: fresh Muse open/login par layout jaisa hai,
  PC Agent bilkul waisa. **Bayein patli icon rail** (64): logo,
  chat, search, spaces, ideas, tasks, connectors, goals,
  library, add (new chat), download (update check), neeche
  STOP + menu (Settings). Har icon asal page/action kholta hai.
- **Upar** gol back button + chat naam wala **gol pill**,
  darmiyan bari chat (gol composer: + file, likhne ki jagah,
  mic voice typing, gol send). Fresh open par chat screen.
- **Dayein panel** (300, tang window par chhup jata hai): gol
  avatar, PC Agent naam, status line, tabs (Kaam/Health/Log),
  **Today** kaam ki list tartib se, Chats search + list,
  neeche profile + bara STOP/Dobara ON.
- **Settings modal** darmiyan mein: bayein list Muse web
  walay naam/tartib mein (General, Browser, Connectors,
  Wallet, Secure store, Permissions, Messaging channels,
  Devices, Data controls, Help & support, Legal info, Log
  out), dayein us setting ka asal content gol cards mein,
  upar X band. PC Agent ke saaray features inhi jagahon par
  map hain; koi feature gayab nahi.
- 150% scaling par rail/right panel/modal sab fit, kuch
  kata/overlap nahi (`UiLayout.ShellLayoutFor` +
  `SettingsModalSizeFor` test pin).

## v0.9.3 fast open (user: loading dair mein open hota hai)

- Wajah: fresh open par Home + Chats + Settings modal teeno
  window se pehle bante thay; Load mein poora RefreshUi +
  floating assistant pehli paint se pehle chalta tha; phir
  prebuild 40ms par ek page bana kar UI thread masroof kar
  deta tha — window khul kar bhi loading lagti thi. Update
  check + security check bhi foran shuru ho jate thay, shell
  store + settings har launch par disk par dobara likhe jate
  thay, logo har jagah alag draw hota tha.
- Fix: fresh open par sirf Chats; Home prebuild tartib mein
  sab se pehle, Settings modal pehle click par; refresh +
  floating pehli paint ke baad (120ms timer); prebuild 2.5s
  baad, har page ke darmiyan 350ms saans; update check 6s,
  security check 4s baad; no-op store update/settings save
  disk par nahi likhta; logo cache; ReadyToRun publish.
- Saboot: `startup.log` mein har step ka kul waqt + apna
  delta (`(+Nms)`), host/form/deferred/prebuild alag steps —
  asal PC par dair ki jagah wahin se saaf parhi jayegi.

## v0.9.4 design safai (user video, 150% scaling)

- Jad: page logical banta tha lekin build ke dauran
  GetPreferredSize pehle hi physical height deta tha, phir
  ScaleControl dobara 1.5x — tile/button/card 2.25x lambay
  khali. Fix: `Theme.LogicalBuildScope` — build ke dauran
  scale 1.0, ScaleControl sirf ek dafa; naapi hui text
  height logical mein badalti hai.
- Heights normal: primary 46, secondary 42, status tile 88,
  live metric 168, care tile 252, page hero 100, hero 184,
  quick card 88 (text-fit hisaab test-pin).
- Settings khaas panel (Browser/Wallet/Help/Legal) logical
  ban kar scale hota hai — heading kata/button patli lakeer
  khatam. Tile label Disk/Temp, SettingRow control 55%.
- Composer page ke neeche pin (Dock Bottom host), send/mic/
  plus 44x44 gol; thread 320.
- Today: RecentWork asal naam + waqt, GroupConsecutive gin
  kar, zyada se zyada 6 row; right bottom 206 (Dobara ON
  poora). PlainActivity har command type ka saaf naam.
- Ghost/scroll: switch par PerformLayout + Invalidate(true),
  page/right/thread scroll par repaint.

## v0.9.5 icons + best colour

- Best colour: logo ke indigo/violet orb se milta professional
  indigo `#4F46E5` primary, gehra slate ink `#16213A`, halki
  thandi satah `#F6F8FC`, safed card, halki indigo icon tile
  `#E6E8FD`, selected/user bubble `#E8EBFA`. Cream/terracotta
  poori app se khatam (Theme/MainForm/Floating hardcoded rang
  bhi slate/indigo), contrast zyada, text saaf.
- Icons: har icon ek style (1.9 stroke, round caps, 20 box),
  sahi matlab wala — login/code = chabi (key), battery, firewall
  (eent deewar), disk, temp, gauge (RAM/CPU), wrench (drivers),
  rocket (startup), copy, video naye; gear daant wala saaf.
  `otp` khali gol daira khatam. Test pin: IconKinds ka har
  icon Icons.cs mein draw hota hai.
- Logo: background box khatam, pura gol circle (bahar
  transparent), app/tray/floating/taskbar sab jagah gol saaf;
  Assets PNG/ICO bhi gol transparent dobara banaye.

## v0.9.6 gol logo + speed (user screenshot + speed shikayat)

- Wajah sabit: floating button par safed gol satah (CardBg
  face) + 10px inset mein chhota logo tha, is liye neeli
  circle poori gol nazar nahi aati thi; binary assets mein
  glow seedha draw honay se alpha 34-40 reh gayi thi, peeche
  safed jhalakta tha. Fix: floating par logo poori gol jagah
  (0,0,size,size), koi safed satah/kinara nahi, form peeche
  gehra rang (safed jhalak nahi), status nishan circle ke
  andar bina safed kinare; rail/avatar/panel PictureBox
  transparent; Logo.cs circle rect aadha pixel inset har
  taraf barabar (pehle dayein/neeche 1px khali, kata lagta
  tha). Assets `docs/make-logo-assets.py` se dobara: konay
  alpha 0, beech alpha 255, mid-alpha sirf kinara.
- Speed wajah + fix: page switch par teen synchronous
  Refresh() (ab sirf invalidate, ek paint); prebuild
  2500+350/page (~7s, ab 900+150, ~3s); deferred refresh
  120→40ms; chhupi window par har 3s poora RefreshUi (ab
  sirf floating halat); controller har command par login +
  alag /devices online check + result se pehle 1s poll
  intezar (ab login jawab ka online istemal, result pehla
  check foran phir adaptive poll); screenshot
  HighQualityBicubic + codec lookup har dafa (ab Bilinear +
  cached codec).
- Har kaam complete: gui.batch beech mein rukay to outer
  result FAIL + completed/total/results data saath (pehle
  ok=true ke andar data.ok=false tha). Bound task step
  complete nahi hota, uncertain rehta hai.


## v0.9.7 rukna-report + speed (user: darmiyan mein ruk jata hai)

- Har failure ke saath `report`: wajah (Roman Urdu), kahan
  ruka, kya ho gaya, kya baqi, agla step, retry/resume
  mehfooz hai ya nahi. Agent (Core StopReport), controller
  (offline/login/timeout/expired) aur relay (pending par
  online/delivered/queuedMs) teeno wajah dete hain.
- Online + delivered ho to controller intezar ek dafa barha
  kar resume karta hai; queue muddat khatam ho to foran
  report, khamosh intezar nahi. Read-only command timeout
  par ek mehfooz dobara koshish; badalne wala kabhi andha
  dobara nahi.
- Speed: poll cap 0.3s, login cache 15s (agent gate asal
  hai), screenshot default fast.
- Relay reconnect: bari send ke doran heartbeat khamoshi par
  socket nahi kaatta (outbound progress = zinda), send-lock
  intezar timeout se alag, purani connection nayi online halat
  nahi bigaadti (generation guard), supervisor loop dobara
  shuru karta hai, sleep/network wake par foran koshish.
  Relay stale hadd 25s -> 60s, auth hadd 30 -> 180/min
  (redeploy lazmi). 5s offline lock (user ne 10 se kam kiya):
  ping 500ms, khamoshi 1.5s, backoff 100-250ms, replaced
  250ms, connect 1.5s + auth 1s, per-socket send lock taake
  purani bari send nayi auth na roke; simulation sabit, sab
  se bura hisaab 4750ms.
  Shuru hua
  command rabta tootne se cancel nahi; result mehfooz,
  reconnect par dobara. Offline/online report Activity Log +
  security log mein.

## v0.9.9 logo PNG fix (user screenshot: peeche kaala, neeli circle poori nahi)

- Wajah: neela orb chhota tha, peeche gehra kaala daira
  (30,27,75 se 5,8,30) background ban kar dikhta tha;
  floating form ka BackColor bhi wahi kaala tha.
- Fix: daira khud poora neela gradient (56,189,248 se
  29,78,216) kinare se kinare tak, bahar transparent,
  kaala/safed background kahin nahi. Floating BackColor
  neela (37,99,235). Assets script se dobara: konay
  transparent, kinare neele opaque, kaale pixel 0 sabit.

## v0.9.8 update download fix (user screenshot: DNS fail, banner atka)

- Wajah: ek hi koshish, har dafa naya random temp file (resume
  mumkin hi nahi), raw English error, fail par banner label
  "Update download ho raha hai..." par atka.
- Core `UpdateDownloader`: 6 koshish, backoff 1/2/4/8/15s,
  har koshish naya handler (DNS taaza, PooledConnectionLifetime
  30s), pakki jagah temp/PcAgent-Update/<version> + .part +
  meta (url/total/ETag), Range + If-Range resume, server 200
  de to saaf shuru, 416 mukammal ho to verify, beech rukna/
  atakna (30s stall) retryable, 408/429/5xx retryable
  (Retry-After izzat, hadd 60s), 404 waghera foran report.
- Verify: size (release API asset size) + SHA-256 (API digest)
  + MZ; kharab file delete + saaf dobara. Verify se pehle
  final naam par move/installer launch kabhi nahi.
- Report Roman Urdu: wajah (DNS alag pehchana), koshish
  gintee, mehfooz MB, agla step, purana version mehfooz.
  Banner progress har koshish/MB, fail par report +
  "Dobara Koshish Karo" enabled, finally button hamesha
  wapas chalta hai.

## v0.10.0 offline asal jad (v0.9.9 par bhi beech offline)

- Wajah sabit: bari result send ke baad ping usi socket par
  result ke peeche queue, relay pong dair se; sendInProgress
  false honay par 1.5s khamoshi heartbeat zinda socket kaat
  deta tha. Reconnect par unacked result dobara, phir wahi
  kaat — Reports 100s timeout, Excel scroll offline, status
  jawab nahi (status serial command chain ke peeche bhi tha).
- Fix: ack-grace size ke hisaab se (500KB > 10s), command
  executing par na kaato, fast lane status/care/permission,
  serial lane EnvelopeProcessor mein, duplicate delivery par
  cached result (kaam dobara nahi), relay delivered pending
  redeliver + offline queue 60->100s, controller online-wait
  15->2s. Simulation worst 4750ms <= 5s lock.

## v0.10.1 health dialog kaam beech (critical errors alert)

- Wajah: critical_events kabhi shutdown-eligible nahi tha
  (5 warning, 10 serious, Level 1/2 System+Application 24h,
  cap 50), lekin AlertRaised har alert par ShowWindow +
  Health page khol deta tha; kaam ke click band walay button
  par par kar "Kaam checkpoint karke PC abhi band kar dein?"
  dialog khul sakta tha (do dafa hua). Dialog sirf us button
  se aata hai, aur shutdown_now bhi sirf alerting/countdown
  mein asar karta hai — phir bhi rukawat + dar ghalat tha.
- Fix: HealthAlert.ShutdownFlow sirf asal extreme flow par;
  ghair-extreme par sirf tray khabar "PC band nahi hoga",
  window/focus nahi cheenna, header Alert 1/3 nahi; band
  button sirf alerting/countdown mein visible.

## v0.10.2 status patti + timer

- User order: screen upar chhoti status patti/pill hamesha,
  kaam wali app dhake nahi; Kaam kar raha hai / Ruka hua hai /
  STOP hai / Offline hai / Mukammal ho gaya, rang hara/peela/
  laal; kaam ka naam + abhi konsa step; timer minute:second,
  kaam rukay to timer NAHI rukega (correction 2026-12-27),
  rukne ka time kab/kitni dair/wajah alag note, mukammal
  report kul + asal kaam + ruka time/wajah, har
  step time note; gintee 23/42; progress na ho to Ruka hua
  hai — wajah, khamoshi nahi.
- Core `WorkStatusTracker`: asal commands se kaam/step/gintee
  (params workName/workStep/workCompleted/workTotal, bound
  task step, gui.batch action i/total), kul timer start se mukammal tak
  kabhi freeze nahi, asal kaam/ruka time alag, no-progress
  15s par ruka + wajah, step timings (kul/ruka/asal) speed ke
  liye, status.ping mein workStatus payload.
- App `StatusPillForm`: upar beech chhoti pill, TopMost,
  focus nahi cheenti, drag jagah yaad, double-click app,
  500ms refresh sirf tabdeeli/second par paint, DPI scale.

## v0.10.7 poora task patti lagatar

- Masla: har command alag session thi — command khatam
  hote hi button band, mukammal report 8s, phir patti
  gayab aur agli command par timer 0 se. User ko patti/
  button sirf command ki second nazar aata tha, darmiyan
  gayab.
- Fix Core `WorkStatusTracker`: ek session = poora task.
  `CompleteCommand`/`FailCommand`/`PauseCommand` task band
  nahi karte — between-commands halat: patti + kul timer
  + Samne dekho lagatar, toggle barqarar, darmiyan waqt
  ruka waqfa wajah ke saath, label "Kaam jaari hai" step
  "Agla step tayyar ho raha hai" (fail par peeli wajah).
  Agli `Begin` usi session ko jaari karti hai (timer/naam/
  wazeh gintee barqarar; auto naam pehchan nahi, sirf
  taskId/wazeh workName groupKey hai — alag group aye to
  purana band, naya timer).
- Task band sirf wazeh signal par: params `workFinal:true`,
  `task.complete` (mukammal), `task.cancel` (ruka report);
  ya `BetweenCommandsGrace` 180s khamoshi par khud band —
  kul time aakhri command tak, report `ReportShownAt` se
  8s dikha kar chhup. Snapshot payload `betweenCommands`.
- Controller `--work-name/--work-step/--work-final`
  (send/direct/gui-batch) params workName/workStep/
  workFinal bhejta hai.

## v0.10.6 update check jad fix

- Screenshot v0.10.2: "Update check fail: Parameter is not
  valid." Jad do jagah band ki: (1) Core `UpdateChecker`
  exception ka English message user ko deta tha aur ek
  nakami par ruk jata tha; (2) mojooda `WrapLabel` ke paas
  dispose shuda shared font reh sakta tha, banner naapte
  hi GDI+ "Parameter is not valid" deta tha.
- Core: `MaxAttempts = 3`, delays 1.2s/3s, har nakami
  (offline 0, 403/429, 5xx, kharab jawab, installer ghayab,
  exception/timeout) par release-page fallback, phir
  dobara koshish. 404 par fallback tasdeeq, retry nahi.
  `RomanUrduFailure` wajah Roman Urdu mein; asal
  `ex.Message` kabhi shamil nahi. Ek waqt mein ek check
  (semaphore), cache fail se kharab nahi hota.
- App: check aur banner UI alag; UI masla check ko fail
  nahi banata. Fail par khud background dobara check
  30s/2m/5m (kul 3), loop nahi. `WrapLabel` naap/paint
  fail par `FreshFont()` se khud recover.

## v0.10.5 background kaam + Samne dekho toggle

- User wazahat: agent ko kaam kaha, mujko bhi usi waqt
  kaam karna hai to agent background mein karta rahe;
  mera kaam ho jaye to mein option ON karon to mujko
  kaam nazar aye jo kar raha hai. Toggle sirf kaam doran.
- Core snapshot `ViewWorkButtonVisible` = sirf active
  session (`_stack.Count > 0`, ruka/STOP/offline doran
  bhi); kaam na ho ya mukammal/fail report grace ho to
  false. `ShowWorkInFront` default OFF/background, naya
  top-level kaam aur mukammal/fail par reset;
  `ToggleShowWorkInFront` kaam baghair ON nahi hota.
  Button text OFF "Samne dekho", ON "Background".
  Payload `viewWorkButtonVisible/Text`, `showWorkInFront`.
  `StatusPillLayout.PlaceViewWorkButton` dayein kinara
  darmiyan, DPI logical size 116x34.
- App patti par painted toggle (child control nahi):
  hover rang, ON hara/OFF neela, drag se alag click
  pehchan. ON par `ShowWindow + ShowSection("kaam")`,
  OFF par `SendWindowToBackground` (minimize, app/kaam
  band nahi). Patti WS_EX_NOACTIVATE barqarar — click
  se pehle focus kabhi nahi chhinta, background kaam
  user ka kaam nahi rokta, window khud samne nahi aati.

## v0.10.4 login session mehfooz

- Jad: session sirf memory mein tha, update/restart par
  khatam; STOP ON halat mein har command/status session
  revoke kar deta tha, is liye login hota hi nahi tha.
- Fix: session DPAPI login.bin mein mehfooz (waqt/Gmail
  check, 15 ghante hadd), restart par wapas lekin fresh
  nahi — sensitive par password dobara. Logout/STOP dabna
  mehfooz session saaf karta hai. Dispatcher revoke sirf
  STOP tabdeeli par; STOP update se khud nahi badalta.
- Password focus jad: patti har 500ms TopMost=true aur
  sirf ShowWithoutActivation tha, focus chheen sakti thi.
  Ab patti+gol button WS_EX_NOACTIVATE, TopMost sirf
  tabdeeli par, panel khulne par hi activate. Password
  khana enabled/TabStop/click-focus, label click focus,
  login page par cursor password mein, refresh card
  Visible sirf tabdeeli par. Kaam na ho patti chhupi.
- Login fail wajah saaf Roman Urdu (Gmail/password/khali/
  lockout baqi waqt), lockout+failed restart par barqarar,
  login box mein set Gmail.

## v0.10.3 crash dialog jad

- Wajah sabit: StatusPillForm.OnPaint `using var` se
  Theme.Font ke cached shared font (13 Bold, 11.5 Bold,
  10 Regular) dispose kar deta tha. Agli paint / doosre
  controls wahi disposed font istemal karke UI thread
  exception dete thay, Program modal crash dialog dikhata
  tha kaam beech.
- Fix: shared font dispose nahi; Theme.Font cache kharab
  (disposed) font khud badal deta hai; patti/floating paint
  guarded; window nazar aane ke baad UI exception par modal
  dialog nahi — log + RecoverFromUiException (patti/floating
  dobara, refresh, tray khabar, 10s throttle). Dialog sirf
  startup par jab window nazar hi na aayi ho.
- Patti visibility correction: sirf active kaam par dikhe,
  kaam na ho to chhupi (STOP/offline par bhi), mukammal/fail
  report 8 second dikha kar chhup jaye. Mukammal DetailLine
  mein kul/asal/ruka wajah + step times sab saaf.
