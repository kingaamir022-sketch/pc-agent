# PC Agent

> **v0.14.1:** Area D+E fix (C#259 tests): foreground patti pehli
> status command se visible, Step N/total gintee + asal naam,
> ruka waqt na barhe, timer grace ke baad wahin se (reset/jump
> nahi), Samne/Background farq, multi hukum plan CapCut target
> sahi tartib se, ui-digest asal Button UIA naam + patti window
> merge + root fail par tree jaari. Design area E: 150% scaling
> par kata fix, rail label, modal/right fit, normal size button,
> colourful Settings.
>
> **v0.14.0:** Teen area fix (C#253/relay71/controller pass
> ke upar): devices list appVersion ab har auth/reconnect par
> asal version se taaza hoti hai (pairing wali 0.1.0 par atki
> nahi rehti, status wali version se match karegi). STOP par
> patti hamesha visible saaf "STOP hai" halat ke saath (kaam
> ho ya na ho), timerRunning paused — kul timer, gintee aur
> ruka waqt wahin rukay, STOP ka waqt kul timer mein nahi
> ginta alag note hota hai; Dobara ON par timer wahin se
> jaari, jump nahi.
>
> **v0.13.2:** GPU note mein poora naam (v0.13.1 push mein GpuCompute reh gaya tha, jad fix).
>
> **v0.13.1:** GPU naam button mein wrap hokar poora dikhta hai (kata nahi), plan target baghair quotes bhi nikalta hai.
>
> **v0.13.0:** CPU/GPU/Auto speed pasand Settings mein. Asal GPU
> pehchan (naam/VRAM/driver, NVIDIA/AMD/Intel), GPU na ho to button
> band + wajah aur CPU normal. GPU/Auto par CapCut ko Windows
> high-performance GPU preference milti hai (CapCut dobara kholne
> par lagti hai). Sach: video/editing GPU par tez hota hai, chhote
> click/type/search CPU par hi tez rehte hain — Auto yahi karta hai.

> **v0.3.0 (2026-12-24):** OTP system khatam. Ab app mein Gmail + apna password
> login hai (password sirf app mein, PBKDF2 hash + DPAPI; relay/controller ko
> sirf login halat). STOP persistent hai — restart/update ke baad bhi auto ON
> nahi hota, sirf app mein "Dobara ON Karo" se ON hota hai. Mana-kaam: agent
> kisi Gmail ko kahin login nahi karti, FB Page/profile access kisi ko nahi
> deti, password/OTP kahin nahi dalti, account security settings nahi
> badalti, payment nahi karti. Neeche jahan purana OTP zikr reh gaya ho, woh
> isi login system se badla samjhein.

**PC Agent** aap ke Windows PC par chalne wali ek chhoti app hai. Is ke zariye
aap Muse ko **"PC Agent Commands"** chat mein likh kar ya bol kar, kisi bhi
zuban mein, PC ka kaam bata sakte hain — aur woh kaam aap ke apne PC par ho
jata hai: Chrome mein kaam, CapCut mein video banana, folder/file banana aur
idhar udhar karna, software install/update, aur PC slow ho ya koi problem ho
to usay dhund kar theek karna.

Agent **sirf aap ki** command manti hai. Kisi website, file ya email mein
likhi hui baat par amal nahi karti.

## Sab se ahem usool

> **PC Agent kabhi blackmail ya koi bhi qanoon ke khilaf kaam nahi karegi.**
> Blackmail/extortion, fraud/scam, kisi aur ka account ya device hack karna,
> chori, kisi ko tang karna ya us ki jasoosi, kisi aur ke naam se dhoka dena,
> virus/malware banana — yah sab mana hai. Aisi command aye to agent inkaar
> kar degi, wajah aap ki zuban mein batayegi, aur agar koi jaiz (qanooni)
> doosra rasta ho to woh pesh karegi.

## Install karna

1. `PC-Agent-<version>-Setup.exe` chalao. Admin permission nahi chahiye;
   app aap ke apne account mein install hoti hai.
2. Agar Windows "Windows protected your PC" dikhaye to **More info →
   Run anyway** dabao. (App par abhi paid digital signature nahi hai, is
   liye yah warning aati hai.)
3. Install ke baad app khul jayegi aur system tray (ghari ke paas chhote
   icons) mein bhi nazar ayegi.

## Pairing (sirf pehli dafa)

Pairing ka matlab hai: aap ka PC sirf aap ke Muse se jur jaye, kisi aur se
nahi.

1. Muse aap ko chat mein ek chhota code dega, masalan `ABCD-2345`.
   Yah code sirf 5 minute chalta hai aur ek hi dafa use hota hai.
2. PC Agent app mein woh code likho aur **Pair karo** wala bara button dabao.
3. Status **"Pair ho gaya"** ho jaye to bas, kaam tayyar hai. Dobara pairing
   nahi karni paregi. Koi secret file ya lambi key aap ko kabhi nahi sambhalni.

## Roz ka istemal

- PC on ho, internet on ho, aur PC Agent chal rahi ho (tray icon nazar aye).
- "PC Agent Commands" chat mein kaam batao — likh kar ya voice mein, jis
  zuban mein chaho.
- Jab Muse aap ke PC par kaam kar raha hoga, tray icon par nishan nazar
  ayega, taake aap ko pata ho ke session chal raha hai.
- Har kaam ka record app ke **Activity Log** mein rehta hai: kya hua, kab
  hua, kamyab hua ya ruk gaya.

## Remote Help — team member ke laptop ki madad (ijazat se full control)

Team member ke laptop mein masla ho to Aamir apne PC se full control
karke driver, settings, apps, files aur network theek kar sakta hai —
**sirf ijazat se**:

- Team member app ke **Remote Help** page se code banata hai aur Aamir
  ko deta hai (code 10 minute valid, ek dafa ka). Code dena ijazat
  nahi hai.
- Aamir code se join kare to team member ki screen par **consent
  screen** ati hai: kaun hai, kya kar sakega, kya kabhi nahi karega.
  Woh **"Ijazat do"** dabaye tab hi control milta hai.
- Session ke doran upar **banner hamesha nazar** ata hai aur
  **"Band karo"** se kabhi bhi band kar sakte hain. Chhupa control
  bilkul nahi; har action ka record log mein banta hai.
- **Password/OTP team member khud likhega**, Aamir kabhi nahi.
  Payment aur ghalat kaam hamesha mana hai. Admin (UAC) ijazat team
  member apne laptop par khud dega.
- Session band honay ke baad koi permanent access nahi rehta;
  dobara madad ke liye naya code + nayi ijazat lazmi hai.

Tafseel aur sach (asal doosre laptop par proof baqi hai):
`docs/REMOTE-HELP.md`.

## Voice aur Chat ke usool (security)

- **Voice (bol kar) command:** sirf aam kaam hoga — app kholna, folder
  banana, video banana waghera. **Security ya sensitive kaam voice par
  bilkul nahi hoga** (file delete, PC band/restart, IP block, settings/
  pairing change), chahe approval bhi di jaye. Awaz ki nakal ho sakti hai,
  is liye yah sakhti hai.
- **Chat (likh kar) command:** kaam shuru hone se pehle **email OTP**
  verify hoga. App mein **"Email OTP"** hisse mein apni email likh kar save
  karein (yah email sirf PC par app se set/change hoti hai, door se koi
  nahi badal sakta). Phir OTP aap ki email par ayega; woh 6-digit code
  **sirf PC par app ki OTP screen mein likhein**.
- **OTP code chat mein kabhi na likhein** — jo chat dekhega woh code
  istemaal kar sakta hai. Muse aap se code kabhi nahi mangega; agar koi
  mange to woh dhoka hai.
- OTP verify hone par chat session **30 minute** ke liye khulta hai.
  Sensitive kaam ke liye **fresh OTP** (5 minute ke andar verify hua)
  lazmi hai. Session band karna ho to app mein **Session Band Karo** ya
  **STOP** dabayein.
- OTP email na set ho ya email bhejne wala system set na ho, to chat ka
  kaam band rahega (fail closed) — voice par aam kaam phir bhi hoga.

## Kaam beech mein ruk jaye to? (Resume — kaam adhoora nahi chhodega)

- **Chal raha approved kaam complete hoga:** agar video edit ho rahi hai
  aur aap 1 ghanta available nahi hain, OTP session expire ho jaye tab bhi
  woh video edit **complete** hogi — export, verify, aur "video tayyar hai"
  wali report aap ke wapas aane par milegi. Kaam adhoora nahi rukega.
- Session expire hone se sirf **naya kaam** aur **nayi sensitive approval**
  rukti hai, chal raha approved kaam nahi.
- Kaam shuru hote waqt us ka **scope** likh liya jata hai: kaun se steps,
  kitne credits, sensitive kaam approved hai ya nahi. Scope ke andar ka
  kaam chalta rahega; scope se bahir ka koi step aye to agent wahin ruk
  kar checkpoint bana degi aur fresh OTP + aap ki approval ka intezar
  karegi.
- **Crash / PC restart / bijli chali jaye** to checkpoint mehfooz rehta hai
  (app band hone ya PC restart se nahi urta). Wapas aa kar naya email OTP
  verify karein (code sirf app mein likhein, chat mein kabhi nahi), to kaam
  **wahin se shuru hoga jahan ruka tha** — shuru se nahi, aur ho chuke
  steps dobara nahi honge. Jo step beech mein kata tha woh "uncertain"
  mark hoga; agent pehle check karegi ke woh hua tha ya nahi, andha-dhund
  dobara nahi karegi.
- App mein **"Ruka Hua Kaam"** hisse mein ruke hue kaam nazar ayenge;
  wahan se aap koi checkpoint hata bhi sakte hain. Ruka kaam 7 din baad
  khud expire ho jata hai.
- **STOP** button hamesha foran rokta hai, chahe kaam chal raha ho.

## Workspaces (har kaam ki alag jagah)

Har project ka apna **workspace** hoga — apni files, apna checkpoint, apne
allowed connectors, apna activity log. Ek workspace ka kaam doosre mein
nahi milega. App ke **Workspaces** hisse mein workspace bana, switch aur
archive kar sakte hain.

## Connectors — har channel ke alag (v0.7.2)

Pehle **channel ka naam likh kar channel banayen** (Connectors
page par upar Channel card), phir usi channel ke neeche sab
connectors connect karein. Har channel ka Claude/ChatGPT/Canva/
ElevenLabs/YouTube waghera **alag** hai — apni connect halat aur
apna account label (masked save hota hai). Kaam se pehle channel
chunna lazmi hai; doosre channel ka connector galti se kabhi
nahi liya jayega, mismatch par saaf rok ayegi. Channel add/edit/
delete app se hota hai, list dictionary tartib mein hai.

**Save folder bhi channel ke naam se:** jo video jis channel ki
hai, save Google Drive ho ya PC, har channel ke naam ka folder
auto banega aur videos usi folder mein save hongi (clips bhi
usi folder ke andar). Galat channel folder mein save rok hai.

### v0.7.3 — channel aur best + folder tartib + schedule

- Har channel ka **rang-daar avatar** (naam ka pehla harf),
  **channel search**, aur har channel card par counts: kitne
  connectors connect, kitni videos, aakhri kaam.
- **Home aur floating assistant** par maujooda channel saaf
  dikhta hai aur wahan se badla ja sakta hai. Galat channel par
  kaam shuru honay se pehle **saaf warning** ati hai.
- **Folder tartib:** `Channel Naam/tarikh/` — us tarikh folder
  mein video + us ka material (script.txt, title.txt,
  caption.txt, thumbnail.jpg, clips folder). Drive/PC dono par
  yahi tartib, koi mix nahi.
- **Schedule:** uploading aaj se **15 din baad** start, video
  upload tarikh se **10 din pehle** banna start. Ek channel ki
  ek din ek video; 4 ya zyada channels hon to ek production
  din mein sab channels ki us din wali videos banti hain.
- **Upload calendar** Connectors page par: kis channel ki kis
  tarikh ko konsi video upload, kitni tayyar/baqi.
- **Voice connector AnyVoiceLab** (user ka diya source,
  anyvoicelab.com long-form TTS): free, 50,000 characters,
  login nahi. Har channel ki apni voice select (platform +
  voice naam) Connectors page par save hoti hai; pipeline
  voice step usi se banta hai. **Terms check 2026-12-26:**
  site ke mutabiq Free plan par commercial use mana hai —
  YouTube monetization/ads/business ke liye Premium lazmi
  hai. Paid option **ElevenLabs** bhi rehta hai.

### v0.7.4 — direct voice system

- Connectors page par channel card mein **"Voice Banao —
  Direct Page"** button: AnyVoiceLab long-form page direct
  khulta hai, isi channel ke Gmail/profile label note ke
  saath (naya channel ho to bhi yahi page; login aap khud,
  agent password/OTP kabhi nahi dalegi).
- Script box mein script paste karein: characters, hisse
  (har hissa 50,000 tak) aur takreeban duration dikhta hai.
  Button script ka hissa **clipboard mein copy** karta hai
  taake page par paste ho jaye; zyada lambi script ho to
  har click agla hissa.
- **Video script ke mutabiq utni hi bari** hogi jitni voice
  hai (50,000 characters takreeban 60 minute).
- **Clips mein voice nahi hogi** — clips sirf visuals; voice
  download karke channel/tarikh folder mein **voice.mp3**
  save + verify hoti hai. CapCut mein voice track pehle,
  clips voice ke hisaab se trim/sync, animation/effects sab.
- Terms wahi: AnyVoiceLab free plan par commercial use mana,
  monetization ke liye Premium lazmi.

### v0.7.5 — live health + Editing Mode

- **Home par "PC ki live halat"**: CPU, RAM (GB ke saath),
  disk khali, GPU aur temperature — har 3 second taaza,
  graph (sparkline) ke saath. Load zyada ho to rang hara se
  peela/laal ho jata hai. Jo sensor na mile woh "— / maloom
  nahi" dikhta hai, jhoota number kabhi nahi.
- **Editing Mode** (Settings se on/off, load ki hadd aur
  mehfooz list badli ja sakti hai): CapCut/editing ke doran
  load hadd (default 85%) se lagaataar zyada ho to sirf
  mehfooz list walay background updaters/helpers band hotay
  hain. **System, browser, document/kaam wala khula app,
  chat/call, editing app aur PC Agent khud kabhi band nahi
  hotay** — list mein likh bhi dein to nahi. Khuli window
  wala app bhi band nahi hota.
- Band ki hui har cheez yaad rehti hai; load normal ho ya
  editing khatam ho to **wapas on** ho jati hai. Home par
  saaf dikhta hai kya band kiya aur kyun, "wapas on karo"
  button bhi hai, aur har action Activity Log mein likha
  jata hai. STOP par kuch band/on nahi hota.

### v0.12.0 — advance operator + colourful design
- agent.plan: Roman Urdu/English hukum se chhota plan, pehla step saboot wala, sensitive hukum blocked.
- Screen yaad: fingerprint + badli cheez diff, ghalat window guard, digest cache 800ms.
- Khud sambhalna: element na mile to alternate naam (Urdu/English) hadd ke andar, duplicate action nahi.
- Muse jaisi report har batch mein: kya samjha, plan, ho gaya, baqi, wajah, waqt, roundtrip.
- Colourful design: har page apna gradient hero, primary/success gradient button, patti gradient kinara, Light/Dark Windows setting se.

### v0.11.2 — offline jad fix release (v0.11.1 wala hi fix, saaf tag se)

- v0.11.1 ka tag purane commit par lag gaya tha jahan ek test
  Windows line-ending (CRLF) par fail hua, is liye Setup/Portable
  assets release par nahi aye. v0.11.2 mein wahi offline fix
  hai, sirf version bump aur test ki line-ending normalize fix
  shamil hai taake saaf tag se assets banen.

### v0.11.1 — offline jad fix: zinda rabta ab kata nahi jata

- **Asal wajah mili:** relay jawab (pong) kabhi kabhi 1.5
  second se dair se ata tha aur app khud zinda socket kaat
  deti thi — phir reconnect, phir wahi kaat, bar bar offline.
  Network theek tha, hadd bohat sakht thi.
- **Make-before-break:** ping ke saath number (seq) jata hai,
  pong par jawab ka waqt (RTT last/ausat/sab se zyada) naapa
  jata hai. 2 second jawab na aye to offline nahi hota —
  urgent probe ping aur **parallel naya rabta** shuru hota
  hai, purana socket zinda rehta hai. Naya rabta jur jaye to
  purane ki jagah le leta hai (swap, offline hue baghair);
  purana jawab pehle aa jaye to naya band ho jata hai.
  Sirf 6 second musalsal khamoshi aur naya rabta bhi na jure
  to asal offline mana jata hai.
- **Sach hisaab:** sust rabte par swap zyada se zyada 5
  second mein, is doran online dikhna barqarar rehta hai.
  Asal network band ho to takreeban 6.5 second mein offline
  saaf nazar ayega — jhoota dawa nahi.
- **Log saaf:** offline ki line sirf asal online se offline
  honay par banti hai; sust rabte ki halki khabar waqfay se
  ati hai, har flap par security record nahi banta.
- **Relay tez:** ping ka pong sab se pehle wapas jata hai,
  har reconnect par bekaar save nahi hota.
- **Watchdog:** relay loop ya heartbeat ruk jaye to khud
  dobara shuru; app crash ho jaye (window nazar anay ke baad)
  to khud safe mode mein dobara khul jati hai, hadd ke saath
  taake crash loop na bane. PC ki sleep setting nahi badli.

### v0.11.0 — advanced operator: element naam se, andaza bilkul nahi, foran kaam

- **Andaza bilkul mana.** Agent ab screen ko samajhta hai:
  Windows UI Automation se har button/textbox/tab ka naam,
  role aur asal jagah parhta hai (`ui-digest`), element
  **naam se dhoond** kar pattern se chalata hai
  (`ui-click`/`ui-type`/`ui-select`/`ui-toggle`).
  Coordinate click sirf aakhri fallback hai, woh bhi
  element ke asal center par aur pehle confirm karke ke
  point ke neeche yahi element hai — 150% scaling wala
  offset (topbar ki jagah bookmarks dab jana) khatm.
- **Foran kaam:** `ui-batch` mein poora kaam ek command
  mein PC par hi chalta hai — find/click/type/waitFor/
  assertText/search steps, har step ke baad verify,
  fail par wajah + chhoti tasveer + wahi se resume.
  Screenshot har step par nahi, sirf zaroorat/fail par.
  Har step ka waqt naapa jata hai, pehla step aur kul
  waqt report mein ata hai.
- **Foran search:** `pc-search` apps/files/settings/
  processes/windows/screen elements sab parallel
  dhoondta hai, pehla natija jaldi, gintee + har hisse
  ka waqt saath. Apps/files ka local index cache hai.
- **Typing pakki:** field mein likh kar readback exact
  check hota hai — pehla harf girna ab pakra jata hai
  aur khud theek hota hai. Password field mein agent
  kabhi type nahi karta.
- **Offline jad:** heartbeat apni ping ko zinda rabta
  samajhta tha, is liye mara rabta (half-open) pakra hi
  nahi jata tha. Ab khamoshi sirf jawab (pong) se naapi
  jati hai — 5 second ke andar khud online, kaam gum/
  duplicate nahi.
- **Login:** asal kaam par session khud aage barhta hai
  (15 ghante, zyada se zyada 7 din), roz login nahi.
  Sensitive kaam ki fresh hadd 30 minute waisi hi hai.
- **Patti:** click-through hai siwae Samne/Background
  button ke — neeche wala control kabhi nahi dhakta.

### v0.10.8 — login session 15 ghante + Samne dekho/Background theek

- Timer patti ab screen ke **neeche beech** mein ayegi,
  upar wali navigation/Bell/bookmarks nahi dhakegi.
  Purani upar wali mehfooz jagah khud chhod di jayegi.
- **Samne dekho / Background** button bara hai aur
  button par click drag nahi banega — chhoti harkat
  par bhi toggle chalega. Background mein patti halki,
  Samne dekho mein poori saaf aur agent window samne.

- Login session ab **15 ghante** hai (pehle 8 ghante tha,
  Aamir order 2026-12-30). Sensitive kaam ke liye fresh
  password wali hadd **30 minute** waisi hi hai.
- Update ke baad purana session agar abhi valid ho to
  us ki expiry khud login waqt + 15 ghante tak barh
  jayegi — dobara login nahi karna parega. Jo session
  pehle hi khatam ho chuka ho woh zinda nahi hoga.

### v0.10.7 — poora task, patti commands ke darmiyan bhi

- Status patti, timer aur **"Samne dekho"** button ab sirf
  ek command ki second bhar nahi ayenge: **poora task**
  khatam honay tak commands ke darmiyan bhi lagatar
  rahenge. Darmiyan patti "Kaam jaari hai — Agla step
  tayyar ho raha hai" dikhayegi, timer wahin se jaari
  rahega (har command par 0 se nahi), toggle ki halat
  bhi barqarar rahegi.
- Command mein masla aye to bhi patti wajah ke saath
  rahegi; agli command usi task ko wahin se jaari karegi.
- Task asal mein khatam ho to mukammal report (kul time,
  asal kaam, ruka time wajah ke saath — commands ke
  darmiyan wala waqt bhi ruka mein note) dikha kar patti
  chhup jayegi. Aakhri command par `workFinal` signal ya
  `task.complete` se foran report; koi signal na aye aur
  3 minute koi agli command na aye to app khud report de
  kar chhupayegi, patti latki nahi rahegi.
- Controller: `--work-name "Poora task"`,
  `--work-step "Dashboard"`, aakhri command par
  `--work-final` (send/direct/gui-batch).

### v0.10.6 — update check khud theek ho jaye

- Update check ek nakami par nahi rukega: GitHub API,
  phir release-page ka doosra rasta, phir thodi dair baad
  khud dobara — kul **3 koshishen**. Phir bhi na ho to app
  khud baad mein dobara check karegi.
- "Parameter is not valid" jaisa andar ka English error
  ab nahi ayega. Wajah saaf **Roman Urdu** mein hogi:
  internet/GitHub jawab/app ke andar ka masla, aur app ne
  kitni dafa khud koshish ki.
- Update banner ka kharab font bhi khud taaza ho jayega,
  taake update milne par banner naapte hi check fail na ho.

### v0.10.5 — background kaam + "Samne dekho" toggle

- Agent ko kaam kaha aur aap ko bhi usi waqt apna kaam
  karna hai to agent **background** mein karta rahega:
  status patti aur gol button keyboard focus kabhi nahi
  chheenenge, window khud samne nahi ayegi, aap ka kaam
  nahi rukega.
- Jab agent kaam kar raha ho, status patti par toggle
  button ayega: pehle **"Samne dekho"** (OFF/background).
  Aap ka kaam ho jaye to isay ON karein — agent window
  samne aa kar Kaam page khul jayega, jo kaam kar raha
  hai woh nazar ayega, button **"Background"** (hara)
  ho jayega. Phir click/OFF karne par window peeche
  chali jayegi aur agent background mein jaari rahega.
- Toggle sirf kaam ke doran hai: kaam na ho to button
  bhi nahi ayega aur patti bhi chhupi rahegi. Naya kaam
  hamesha background se shuru hoga. Kaam mukammal honay
  par report dikha kar patti chhup jayegi.

### v0.10.4 — login update ke baad mehfooz

- Login session ab mehfooz save hota hai (wahi PC/user):
  update/restart ke baad waqt baqi ho to dobara login nahi
  mangega. Sensitive kaam par password dobara lagega.
- STOP pehle se ON ho to status check login khatam nahi
  karega; STOP update/restart se khud nahi badlega.
- Password khana click par focus/cursor pakdega; status
  patti aur gol button keyboard focus kabhi nahi
  chheenenge, kaam na ho to patti bilkul nahi ayegi.
- Login na ho to wajah saaf ayegi: Gmail ghalat, password
  ghalat, khali, ya kitni dair band hai. Login box mein set
  ki hui Gmail pehle se likhi ayegi.

### v0.10.3 — crash dialog kaam beech nahi

- Status patti paint shared font band kar deti thi, is liye
  agli paint par "PC Agent mein ek masla aa gaya hai" dialog
  aa sakta tha. Woh jad theek hai.
- Window khulne ke baad UI masla ho to modal dialog nahi
  ayega: app khud patti/floating dobara bana kar recover
  karegi, tray khabar degi, kaam jaari rahega.
- Status patti ab hamesha nahi rehti: sirf kaam start
  honay par aati hai, kaam na ho to chhupi rehti hai.
  Kaam mukammal hotay hi kul time, asal kaam, ruka time
  wajah ke saath aur har step ka time dikha kar kuch dair
  baad chhup jati hai.

### v0.10.2 — status patti + timer

- Screen upar chhoti status patti hamesha rehti hai, kaam
  wali app ko zyada nahi dhakti. Drag se jagah badal sakte
  hain, jagah yaad rehti hai; double-click par app khulti hai.
- Patti par halat rang ke saath: **Kaam kar raha hai**
  (hara), **Ruka hua hai** (peela, wajah ke saath), **STOP
  hai** (laal), **Offline hai** (laal), **Mukammal ho gaya**
  (hara).
- Kaam ka naam, abhi konsa step, gintee (masalan 23/42) aur
  timer minute:second saaf dikhta hai. Kaam rukay to bhi
  timer NAHI rukta — start se mukammal tak kul time chalta
  rehta hai. Rukne ka time alag note hota hai (kab, kitni
  dair, wajah); mukammal report mein kul time, asal kaam
  time aur ruka time/wajah saaf milta hai. Har step ka time note hota hai taake pata chale
  konsa step slow hai.
- Kuch dair naya progress na aye to patti khud "Ruka hua
  hai — wajah" dikhati hai, khamoshi nahi rehti.

### v0.10.1 — health dialog kaam beech nahi

- Windows critical errors (24 ghante mein 5 par khabar,
  10 par serious) par PC band nahi hota, safe-repair +
  khabar hoti hai — yeh extreme danger nahi hai.
- Aisi khabar par app window zabardasti samne nahi aati
  aur "Abhi band karo" button sirf asal extreme danger
  par dikhta hai, taake kaam beech dialog na khule.
- Band sirf extreme danger par: active malware/intrusion,
  CPU 100°C+, battery khatam charger baghair, hamlay ke
  saath protection band, ya 20+ ghair-majaz koshishen.

### v0.10.0 — offline asal jad fix

- Bari screenshot/result ke peeche pong rukne par app zinda
  connection khud kaat deti thi, phir wahi result dobara —
  yahi loop tha. Ab ack-grace hai, socket nahi kat-ta.
- Status/care/permission fast lane mein hain; lambi GUI
  command ke peeche queue mein nahi rukte.
- Duplicate delivery par wahi result wapas, kaam dobara
  nahi; command gum nahi. Offline ho to 5 second andar
  khud online (internet theek ho), kaam wahi se jaari.

### v0.9.9 — logo poora gol neela, background nahi

- Logo PNG jaisa: peeche kuch nahi (transparent), kaala ya
  safed background bilkul nahi.
- Sirf poora gol neela daira kinare se kinare tak — floating
  button, app, tray, taskbar aur installer sab jagah wahi.

### v0.9.8 — update download DNS/network fix

- Update download par internet/DNS masla aye (masalan
  "No such host is known") to app khud 6 koshish karti hai,
  har koshish ke baad ruk kar (1, 2, 4, 8, 15 second), har
  koshish par DNS taaza parha jata hai.
- Aadha download mehfooz rehta hai; agli koshish ya app
  dobara khulne par download wahi se jaari hota hai
  (resume), shuru se nahi.
- Mukammal file size + SHA-256 (release se mile to) + asal
  installer nishan se verify hoti hai; kharab file phenk kar
  saaf dobara download hota hai, verify se pehle installer
  kabhi nahi chalta.
- Phir bhi na ho to banner par saaf Roman Urdu report —
  wajah, kitni koshish, kitna download mehfooz, agla step —
  aur "Dobara Koshish Karo" button. Banner "download ho raha
  hai" par atka nahi rehta; purana version chalta rehta hai.

### v0.9.7 — rukay to report + speed

- Kaam darmiyan mein rukay (agent offline, login khatam, app
  band, command fail/timeout, GUI atakna) to khamoshi nahi:
  saaf report milti hai — wajah, kahan ruka, kya ho gaya,
  kya baqi, agla step.
- Agent online ho aur kaam chal raha ho to intezar barha kar
  wahi kaam mukammal hota hai; sirf parhne wala kaam timeout
  par ek dafa khud dobara hota hai. Badalne wala kaam andha
  dobara kabhi nahi — pehle verify, phir sirf baqi hissa.
- Speed: jawab check tez (poll 0.3s), login check 15s cache,
  screenshot default fast, batch istemal.
- Relay offline atke nahi: bari result bhejte waqt rabta khud
  nahi kaatta, toote to 250ms se khud dobara jurta hai, sleep/
  network wapas anay par foran koshish. **5 second lock:**
  kaam ke darmiyan offline ho to 5s ke andar khud online
  (internet theek ho; ping 500ms, khamoshi 1.5s, backoff
  100-250ms, connect 1.5s + auth 1s; simulation test se
  sabit, sab se bura hisaab 4750ms). Online
  hote hi kaam wahi se jaari. Offline/online report
  Activity Log mein — kab toota, kab jura, kaam wahi se jaari,
  mukammal steps dobara nahi.

### v0.9.6 — gol logo + speed

- Logo ke peeche safed background khatam: floating button par
  poori neeli gol circle kinare tak, app/tray/taskbar sab
  jagah transparent background, kata nahi.
- Speed: page badalna/click jawab tez, command jawab mein
  fazool intezar khatam, screenshot tez, pages jaldi tayyar.
- Har kaam complete: aadha ruka kaam kamyab nahi lagta,
  kitna hua/kitna baqi saaf milta hai.

### v0.9.5 — icons + best colour

- Har icon saaf, sahi matlab wala, ek hi style; login/code
  chabi, battery, firewall, disk, temp alag pehchan.
- Best professional colour: indigo + slate, halki thandi
  satah, safed card, text saaf parha jata hai.

- Logo pura gol circle mein, background box nahi — app, tray,
  floating, taskbar sab jagah saaf.

### v0.9.4 — design safai (user video)

- Tile/card/button ki khali lambai khatam: page ab ek hi dafa
  scale hota hai (dohri scaling jad thi), heights normal.
- Kuch kata nahi: tile label (Disk/Temp), Settings har tab ki
  heading, Relay URL — sab poora.
- Chat composer page ke neeche pin, hamesha nazar aata hai;
  send/mic gol square, laal khali box khatam.
- Right panel Today mein asal kaam ke naam + waqt, ek jaisay
  kaam gin kar ek row; Dobara ON poora dikhta hai.
- Page badalne/scroll par ghost, overlap aur khali safed
  hisse khatam.

### v0.9.3 — fast open (loading dair fix)

- Window **foran** khulti hai: fresh open par sirf Chats banta
  hai, Home/Settings modal/baaki pages window ke baad
  background mein saans le le kar tayyar hote hain.
- Data refresh, floating assistant, update check aur security
  check sab window nazar aane ke **baad** chalte hain.
- Har startup step ka waqt `startup.log` mein alag alag likha
  jata hai taake dair ki asal jagah saaf pata chale.

### v0.9.0 — Muse web layout same-to-same

- Bayein **patli icon rail** (chat, search, spaces, ideas,
  tasks, connectors, goals, library, add, download, menu),
  upar back + chat naam wala gol pill, darmiyan bari chat
  (mic ke saath gol composer), dayein avatar/status/Today
  panel. **Settings** darmiyan modal mein khulta hai — bayein
  list, dayein content, X se band. Har option jahan Muse
  mein hai wahi jagah, har button asal kaam karta hai.

### v0.8.1 — kata text fix (user screenshot)

- 150% scaling par sidebar ke **saaray 12 nav bina scroll** fit
  (Activity Log poora dikhta hai), search + profile bhi saath.
- Har page ke card/tile/button ki height asal DPI par banti
  hai — PC Health jaisay page par subtitle/value neeche se
  kata nahi hota.
- Floating gol button chhota (56) aur page ke neeche safe
  jagah, taake aakhri button us ke neeche na dhake.

### v0.8.0 — same to same Muse design

- **Sidebar bilkul Muse jaisi**: logo+naam, **+ New chat**,
  **Chats search**, nav list, phir **Chats list tartib se**
  (main pehle) — har chat row click par wahi chat khulti hai,
  right-click par naam badlo/archive. Neeche STOP aur profile.
- **Chat screen Muse jaisi**: gol composer (+ file, likhne ki
  jagah, gol send), bubbles, har message par **Copy** button,
  apne message par **Edit** button (composer mein wapas lata
  hai). Chats card se naam badlo/archive bhi hota hai.
- **Settings Muse-jaisi rows mein**: har setting ek saaf row —
  naam+tafseel bayein, control dayein; Pairing/Login/Ijazat/
  Connectors/Khyal ke button asal page kholte hain, About mein
  version + Update Check. Koi dead button nahi.
- Har page isi shell mein, cream satah, gol konay, naram
  border, terracotta sirf jahan Muse mein hai. 150% scaling
  par search+nav+profile sab fit, kuch kata nahi.
- Preview: `docs/mockups/design-v080/`
  (`docs/make-design-v080-mockups.py`).

### v0.7.6 — live health best design

- Home par har cheez ka **apna gol card** hai — CPU, RAM, Disk
  khali, GPU, Temperature: bara number, tafseel aur apna
  chhota graph. Rang sirf usi card ki halat par badalta hai
  (hara/peela/laal), poori screen laal nahi hoti.
- Editing Mode mein band ki hui cheezein **saaf rows** mein
  dikhti hain — naam, wajah aur "band hai" nishan ke saath.

- **Wake schedule**: battery khatam (charger nahi) ya PC had
  se zyada garam ho to band honay se pehle on honay ka
  schedule lag jayega — charger lagne par on (BIOS Wake-on-AC
  ho to), garmi par thanda honay ke baad on. Wake timer
  hibernate se jagata hai; full shutdown se BIOS RTC chahiye,
  na ho to app saaf bata degi. Kaam wahin se start hoga
  jahan ruka tha.

App ke **Connectors** page par har platform ka card hai: Canva,
CapCut, ChatGPT, Claude (Cloud AI), ElevenLabs, Facebook, Gemini,
Google Drive, Ideogram, Leonardo, Pexels, Pixabay, Suno, Udio,
YouTube. Har card par maqsad, free/paid aur halat saaf likhi hai.
**Connect Karo** dabane par browser khulega — login aap khud
karenge, agent password/OTP kabhi nahi dalegi. Phir "Login Ho
Gaya — Tasdeeq Karo" dabayen. Jo cheez jis kaam ke liye connect
ho woh kaam wahi se hoga: script/title/description Claude se,
thumbnail ChatGPT se, design Canva se, voice ElevenLabs, music
Suno/Udio, stock Pexels/Pixabay, edit CapCut, upload
YouTube/Facebook, save Google Drive.

- Platforms connector registry mein register hoti hain: sirf label,
  platform, masked account, login ka tareeqa (browser profile / API key
  secure entry / OAuth / desktop app), allowed kaam aur credits ki notes.
- **Password ya API key kabhi chat/command mein nahi** aur registry mein
  plain nahi rehti.
- Connector sirf usi workspace mein chalega jahan allowed ho, verified
  session ke saath, aur **credits kharch hone se pehle approval** lazmi
  hai (ya woh kharch pehle se approved task budget mein ho).
- **ElevenLabs usool:** free voice/limit ke liye 4–5 Gmail account banana
  ya quota khatam hone par account badalna ElevenLabs ki policy ke khilaf
  hai (ek user ke liye ek free account; free plan commercial kaam ke liye
  nahi). Agent aisa workflow nahi karegi. Jaiz tareeqa: ek paid plan
  commercial kaam ke liye, ya plan ke andar voice library/design.

## Video pipeline (mukammal workflow, v0.6.8)

## Floating Assistant (v0.7.1 — Facebook chat-head jaisa)

Screen ke konay par **gol assistant button** hamesha upar rehta
hai, bilkul Facebook chat-head ki tarah. **Drag** karke jagah
badlein — jagah yaad rahegi. **Click** par chhoti chat panel
khulti hai: kaam likhein aur bhejein, status chip aur **STOP**
button wahin hai. Panel band karein to gol button wapas aa jata
hai. **Right-click** par menu: App kholo, Assistant chhupao,
STOP. Settings mein **Floating Assistant** toggle se on/off hota
hai (tray menu se bhi dikha/chhupa sakte hain). Login na ho to
panel login page ki taraf ishara karega; STOP par gol button par
**laal nishan** aayega aur kaam band rahega.

## Design (v0.7.0 — same-to-same Muse shell)

Muse-jaisa halka design: cream satah, halka sidebar saaf list
icons ke saath, gol konay, naram saaye, soft chips aur chat
bubbles. Har page ki preview `docs/mockups/design-v069/` mein hai.

Video ka kaam checkpoint steps mein isi tartib se hoga, har step par
connector, halat, source, credits aur output file likhi jayegi, taake
beech mein rukne par wahin se resume ho:

1. **Title search pehle**, phir title **analyze tools** se check, phir
   **cloud AI (Claude)** final title — cloud OK kare (title-ok approval)
   to script ki taraf.
2. **Script bhi isi tarha**: analyze tools se check, phir cloud AI final
   script + description (script-ok approval); script YouTube policy par
   self-check + checklist workspace mein.
3. Sab galtiyan set hon to **cloud AI se har cheez ke prompts** — video
   clips ke scene-by-scene, thumbnail ke.
4. Har prompt wahan bheja jayega jahan banna hai: **clips prompts tartib
   se clip generator ko**, **thumbnail prompt ChatGPT ko** (thumbnail
   sirf ChatGPT se). Paid/credits par kharcha pehle dikha kar approval.
5. Clips/thumbnail ban jayen to agent **clips folder bana kar sab save**
   karega, phir **CapCut on karke script ke mutabiq editing** —
   animation/effect jo kuch lagna ho sab — export + verify.
6. Video ban jaye to **Muse ko bheji jayegi ya jahan aap select karein**
   wahan save hogi: Google Drive, PC folder, YouTube ya Facebook.

Original content hamesha, copy kabhi nahi.

## Koi hamla kare to?

Agar koi aap ke PC ya accounts par hamla karne ki koshish kare, to agent
koshish record karegi (IP address, waqt, kis device/account se), aap ko
foran Roman Urdu mein alert bhejegi, aur app ke **Security** hisse mein
sab nazar ayega. Wahan se ek tap par **saboot (evidence) export** ho jata
hai jo FIA Cyber Crime Wing ya platform ko report karne ke kaam ata hai.
IP ki location takreeban hoti hai; asal shakhs ka naam/pata sirf police/
adalat ISP se le sakti hai. Agent hamla-awar ko wapas hack **nahi** karegi —
yah khud qanoon ke khilaf hai. Us ke bajaye IP block, saboot mehfooz, aur
report — yahi mehfooz aur qanooni rasta hai, aur app mein recovery
checklist bhi milegi (scan, passwords badalna, sessions band karna).

## STOP button — sab kuch foran rokna

- App mein bara **STOP** button hai. Dabate hi agent har nayi command rok
  degi. Dobara chalana ho to app mein **Dobara chalao** dabao — yah sirf PC
  ke samne betha shakhs (aap) kar sakta hai, door se koi nahi.
- Keyboard shortcut bhi hai: **Ctrl + Alt + Shift + S**.

## Approval ka matlab

Kuch kaam hassas (sensitive) hain: file delete karna, PC band/restart karna,
koi program zabardasti band karna, waghera. Aise kaam par agent ruk jati hai
aur Muse pehle chat mein aap se poochta hai. Aap **haan** kahen tab hi woh
kaam hota hai. Password, OTP aur payment par bhi hamesha aap ki marzi lazmi
hai — agent khud kabhi nahi karegi. Sensitive kaam sirf chat se hoga,
fresh email OTP verify ke baad; voice par kabhi nahi.

## Settings

- **Windows ke saath chalao:** PC on hote hi agent khud chal jaye.
- **Permission mode:** "Har dafa poochho" (default, zyada mehfooz) ya
  "Normal". Dono mein hassas kaam par approval lazmi rehti hai.
- **Update check karo:** naya version ho to app bata degi; ek tap par update
  ho jayega, dobara download/install ka jhanjhat nahi.

## PC kharab ho to? Pehle solve, shutdown sirf bohat bade khatray par

Agar PC par koi kharabi mehsoos ho to agent pehle aap ko alert karegi:

- **Har aam/serious masla** (blue screen history, disk kharab honay ki
  warning, RAM/CPU zyada, Defender/Firewall band, services band, disk
  jagah kam): agent **masla solve karne ki koshish khud karegi** (safe
  repairs), alert mein batayegi kya theek hua aur kis step ke liye aap
  ki approval chahiye — **PC band nahi hoga, kaam chalta rahega**.
- **Sirf bohat bada khatra** (active malware/intrusion chal raha ho, CPU
  had se zyada garam ke hardware kharab ho sakta ho, hamlay ke waqt
  Defender/Firewall band): **3 alerts** ayenge, har alert 5 minute ke
  waqfay se (app mein popup +
  awaz, chat mein khabar, email set ho to email bhi). Har alert mein masla,
  severity, alert number (1/3, 2/3, 3/3) aur bacha hua waqt likha hoga.
- Jawab dein — **"Mein dekh raha hoon"**, **"Band mat karo"** ya
  **"Abhi band karo"** — app ke button se ya chat se (OTP session ke saath).
  Koi bhi jawab auto-shutdown cancel kar dega. Voice se sirf health status
  pooch sakte hain, shutdown voice se cancel nahi hota.
- 3 alerts ke baad bhi jawab na mile to **2 minute ka countdown** app mein
  nazar ayega, phir mehfooz shutdown: chal raha kaam pehle checkpoint hoga,
  video edit chal raha ho aur masla emergency na ho to pehle video
  complete/export hoga (mehdood intezar), emergency (malware/hamla/overheat)
  mein network isolate karke, saboot export karke PC band hoga.

## PC dobara on ho to: pehle problem solve, phir kaam resume

Auto-shutdown ke baad PC on karne par agent khud start hogi (Windows ke
saath start default ON hai) aur **pehle PC ki health check karegi, phir
masla solve karegi, us ke baad hi kaam resume hoga**:

1. Shutdown ki wajah aur ruka hua kaam app mein Roman Urdu mein nazar ayega.
2. Safe auto-repairs khud honge: Defender/Firewall wapas ON, band services
   restart, Defender scan/quarantine, hamla-awar IP block, temp/cache saaf,
   startup bojh kam, disk jagah sirf temp se khali.
3. Destructive step (files delete, driver install) fresh OTP + aap ki
   approval ke baghair nahi hoga.
4. Hardware masla (disk kharab, fan/overheat, battery) agent khud theek
   nahi kar sakti — exact wajah aur aap ko kya karna hai, woh alert mein
   likha ayega. PC band nahi hoga aur kaam chal sakta hai; sirf bohat
   bada khatra baaki ho to resume ruka rahega.
5. Repair ke baad health dobara check hogi. Sab theek ho to naya OTP
   verify karein, phir kaam **wahin se shuru hoga jahan ruka tha** —
   mukammal steps dobara nahi honge. Kaam pehle hi mukammal ho chuka ho
   to us ki report nazar ayegi. Repair fail ho to sach bataya jayega,
   jhooti "solve ho gaya" khabar kabhi nahi.

Health settings (bade-khatray auto-shutdown ON/OFF, alerts ka waqfa) sirf PC
par app se badalti hain — door se ya voice se nahi.

## Khyal — har cheez ka khyal

App mein **Khyal** page hai jahan aap ke PC ki har cheez ki halat ek jagah
nazar aati hai: temperature, disk ki jagah aur sehat, RAM/CPU ka bojh,
battery, Defender/Firewall, Windows Update, drivers, startup bojh,
internet, crashes, disk safai, backup aur aap ke kaam ki hifazat. Upar
kul halat ka score (0–100) bhi likha hota hai.

- **Har ghante halka check, roz gehra check** agent khud karti hai —
  aap ko kuch karne ki zaroorat nahi. Gehre check mein Windows Update,
  drivers aur disk safai bhi dekhi jati hai.
- **Safe masla khud solve:** jo masla mehfooz tareeqay se khud theek ho
  sakta hai (misal temp/cache ki safai, Defender/Firewall wapas ON
  karna), agent khud solve karke bata deti hai ke kya theek kiya.
- **Approval queue:** jis kaam ke liye aap ki ijazat lazmi hai (Recycle
  Bin khali karna, Windows Update lagana, driver install karna), woh
  approval queue mein aa jata hai. Aap ki haan ke baghair woh kaam
  kabhi nahi hoga.
- **Backup sirf aap ki choice par:** aham folders ki backup tabhi shuru
  hogi jab aap khud Khyal page par folder aur backup ki jagah chunein
  ge (rozana ya hafta). Jab tak aap na chunein, agent khud se koi copy
  shuru nahi karegi — sirf Documents/Desktop ka size dikhayegi taake
  aap faisla kar saken. Backup set karna sirf PC par app se hota hai,
  chat/voice se kabhi nahi; backup chalana chat se fresh login aur
  aap ki approval ke saath hota hai, voice par nahi hota.
- **Roz subah report:** har roz subah 6 bajay (Pakistan time) ke baad
  "PC ka khyal" report tayyar hoti hai — kul halat kaisi hai, kya theek
  hai, agent ne khud kya solve kiya, aur aap ko kya karna hai.
- **"Maloom nahi" usool:** jis cheez ka data na mile (misal is PC par
  temperature sensor hi na ho), wahan saaf "Maloom nahi" likha aayega.
  Agent andaza kabhi nahi lagayegi aur woh cheez score mein shamil
  nahi hogi — jhoota score kabhi nahi dikhega.
- **STOP par auto khyal band:** STOP dabate hi auto check, backup aur
  report sab ruk jate hain, sirf halat nazar aati hai. Dobara ON
  karne par khyal phir shuru ho jata hai. Khyal wala hissa PC kabhi
  band nahi karta — PC band sirf bohat bade khatray par hota hai
  (upar wala health usool).

Chat mein aap kabhi bhi pooch sakte hain: "PC ka khyal kaisa hai?" —
halat, score aur rozana report wahin mil jayegi.

## Ijazat — kaun sa kaam agent kar sakti hai

App mein **Ijazat** page hai: video editing, profiles/Pages dekhna,
comments ka reply (policy rules ke mutabik), PC settings, shutdown/
restart, files/folders, apps, Chrome/web, downloads/uploads aur
system repair — sab pehle se **ON** hain, jaisi aap ne ijazat di
thi. Koi category OFF kar dein to agent woh kaam nahi karegi aur
saaf wajah batayegi. **Nayi ijazat** aur **naya mana-kaam** bhi
wahin se khud add/edit/delete kar sakte hain. Hamesha mana kaam
(account login, Page access dena, password/OTP, payment,
blackmail) toggle se bhi ON nahi hota. Ijazat sirf app ke andar
badalti hai — chat/voice se kabhi nahi, aur har tabdeeli log mein
likhi jati hai. App double-click par foran khulti hai (splash
pehle, baaki kaam background mein); doosri dafa click par wahi
window saamne aa jati hai.

## Muse jaisa shell (chats, goals, schedules, approvals)

App mein Muse jaisa mahaul bhi hai: har kaam ki apni **named chat** (apni
history, kuch mix nahi), **memory** mein aap ke rules (Roman Urdu,
completion rule, alert settings — sirf app se badalte hain, password/OTP
kabhi save nahi), **goals** progress count ke saath (misal videos 33/2000,
agla step, kis par ruka hai), **schedules** PKT time par (roz/hafta/
interval, missed run sirf ek dafa catch-up), **proactive check-in**
subah/dopahar/shaam (quiet hours ka khayal, sirf asal update par, STOP par
band), **approval cards** exact action ke saath (approve/deny, expiry;
sensitive par fresh OTP lazmi), aur **progress reports** jo aap ke wapas
anay par milengi.

Sach wali baat: Muse ka dimagh Muse mein hi rehta hai secure relay se;
yeh app PC par haath + shell hai, is ke andar alag Muse model nahi hai.

## Kharcha: 0 — koi token, koi subscription nahi

PC Agent aap ke apne PC ke liye hai aur is ka **koi kharcha nahi**: na
token, na subscription, na paid API. Core agent, chats, workspaces,
memory, goals, schedules, proactive check-in, health alerts aur resume —
sab bilkul free chalta hai. App mein upar **"Kharcha: 0"** likha nazar
ayega.

- **Relay** sirf Cloudflare **free tier** ke liye design hai (ek user),
  limits is tarah rakhi hain ke free had se bahir na jaye. Direct
  loopback mode mein relay ki zaroorat hi nahi.
- **OTP email** free tareeqay se: aap ki apni Gmail SMTP/app-password
  (sirf app mein secure entry) ya free-tier provider. Provider ki apni
  free limit lagu hogi; agent kabhi paid email nahi lega.
- **Connectors** par saaf label hoga: free / local / credits / paid.
  Paid/credits wala kaam **optional** hai — pehle kharcha dikhaya jayega,
  free/local tareeqa pehle pesh hoga (misal ElevenLabs ki jagah Windows
  ki local TTS voice, paid generation ki jagah CapCut free templates),
  aur paid step sirf aap ki wazeh approval se hoga. Agent **kabhi khud
  nahi kharidta, upgrade ya subscribe nahi karta**.
- Sach wali baat: bahir ki platforms (ElevenLabs, CapCut premium waghera)
  ke apne plan/credits un ke hain aur optional hain. Muse AI chat aap ki
  mojooda Muse access se chalta hai — PC Agent us ke ilawa koi alag
  kharcha nahi mangta. Free tiers hamesha un ke rules ke andar use honge,
  limit se bachne ke liye account ghumana mana hai.

## Sach wali hadein (honest limits)

- PC band, internet band, ya agent band ho to kaam nahi hoga.
- Koi bhi system **100% hack-proof** nahi hota — yah wada hum nahi karte.
  Lekin pairing, encryption aur approval ke baghair koi aap ke PC tak
  pohanch nahi sakta, aur har kaam log mein nazar ata hai.
- Kuch bank/game apps automation block kar sakti hain.
- Cable lagana jaisa physical kaam agent nahi kar sakti.
- "Har kaam" ka matlab hai: har woh kaam jo PC ke andar software se mumkin
  aur qanooni ho. Jo na ho sake, us ki wajah wazeh batayi jayegi.
- Email account ki hifazat bhi is system ka hissa hai: agar kisi ko aap ki
  email ka password mil jaye to woh OTP parh sakta hai. Email par mazboot
  password aur 2-step verification lazmi rakhein.

## Uninstall

Windows Settings → Apps → PC Agent → Uninstall. Pairing/settings ka data
`%LOCALAPPDATA%\PC Agent` mein rehta hai taake dobara install par pairing
na toote; mukammal reset chahiye to woh folder khud delete kar dein.

---

Developer docs: [ARCHITECTURE.md](docs/ARCHITECTURE.md) ·
[SECURITY.md](docs/SECURITY.md) · [PROTOCOL.md](docs/PROTOCOL.md)
