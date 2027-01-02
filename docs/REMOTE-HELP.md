# Remote Help — team member ke laptop ki madad (design + sach)

Aamir ki requirement: team member ke laptop mein masla ho to Aamir
apne PC se full control karke sab theek kar sake — driver install,
settings, apps, files, network, everything. Lekin **sirf ijazat se**:
team member code de, us ki screen par saaf ijazat, kabhi bhi band,
har action log, chhupa control bilkul nahi, password/OTP Aamir
nahi likhega (host khud), admin/UAC ijazat host apne laptop par
dega.

Yah system maujooda PC Agent par hi bana hai: wahi relay (Cloudflare
Worker + Durable Object, zero-cost), wahi encrypted envelope
(ChaCha20-Poly1305 + HMAC), wahi command dispatcher/OS layer
(mouse, keyboard, screenshot, shell, files, apps, system, power).
Naya sirf **session + consent** hai. Permanent pairing se alag hai:
Remote Help se koi permanent access nahi banta.

## Kaise chalta hai (host = team member, controller = Aamir)

1. Host PC Agent app mein **Remote Help** page kholta hai,
   "Madad lo" card mein **"Madad ka code banao"** dabata hai.
   Relay ek-dafa ka code deta hai (`XXXX-XXXX`, 10 minute valid,
   single use, 5 ghalat koshish par jal jata hai). Relay code ka
   sirf SHA-256 hash rakhta hai.
2. Host code Aamir ko deta hai (phone/chat). Code dena **ijazat
   nahi** hai.
3. Aamir apne PC par Remote Help page ke "Madad karo" card mein
   code likh kar join karta hai — ya Muse controller se
   `remote-help-join` chalata hai. Controller session secret bana
   kar code-derived key (PBKDF2, pairing wala tareeqa, alag AAD
   `pc-agent-remote-help-v1`) mein lapait kar bhejta hai; relay
   sirf opaque payload dekhta hai, secret nahi khol sakta.
4. Host ki screen par **consent screen** ati hai: kaun hai (naam +
   PC naam), woh kya kar sakega, kya kabhi nahi karega, tasdeeqi
   nishan (dono taraf ek jaisa, masalan `K7QX-3M9P`, phone par
   mila sakte hain), aur scam warning ("koi bank/company kabhi
   yah code nahi mangta"). Host **"Ijazat do"** dabaye tab hi
   control milta hai; "Nahi, band karo" ya 3 minute jawab na de
   to session band, koi command nahi chalti.
5. Session ke doran host ki screen ke upar **banner hamesha nazar**
   ata hai: kaun control kar raha hai, kitni der se, aakhri
   action, aur bara **"Band karo"** button. Banner chhupana
   mumkin nahi; band karna matlab session band karna.
6. Aamir screen dekh kar click/type/shell/app se kaam karta hai
   (app ke controller panel se, ya `remote-help-send` se). Har
   command encrypted envelope mein jati hai, origin
   `remote-help`, session se bandhi (`params.helpSessionId`).
7. Session band: host "Band karo" dabaye, Aamir band kare, STOP
   dab jaye, app band ho, 30 minute koi kaam na ho (idle), ya
   4 ghante ki sakht hadd — jo pehle. Secret host ki memory se
   mit jata hai. Dobara madad = naya code + nayi ijazat.
   Restart ke baad session wapas nahi ata.

## Scope: full control, lekin hamesha-mana kabhi nahi

Ijazat ke baad maujooda saari command chal sakti hain: screenshot,
mouse/keyboard/UI, apps kholna/installer, files, shell
(PowerShell/cmd), system info/services/events, network settings
shell se, driver install (`pnputil`, installer), restart/shutdown.

Hamesha mana (PolicyGuard + RemoteHelpPolicy, host app enforce
karti hai, controller mirror bhi):

- **Password/OTP likhna** — host khud likhta hai. Secret param
  (password/token/OTP key) wali command bhi mana hai.
- **Payment/paisay** ka kaam.
- **Ghalat kaam** (blackmail, fraud, hacking, credential chori
  waghera) — maujooda policy list.
- **Clipboard parhna** (`clipboard.get`) — us mein password ho
  sakta hai.
- **Session se aage rehne wala kaam**: task/schedule/pipeline/
  connector kharcha — ijazat sirf is session ki hai.
- **Chhupa control**: PC Agent band karna, log mitana
  (`activity/security/remote-help.jsonl`), Defender/Firewall
  band karna, scheduled task/Run key se permanent access banana.
- **Local-only cheezein**: pairing, settings, Gmail login, Ijazat
  page badalna, channel/connector connect — remote se kabhi nahi.
- Host ke **Ijazat page** par jo category OFF hai woh Remote Help
  mein bhi OFF rahegi (masalan pc_power OFF to restart mana).

## Sensitive aur admin kaam

Delete, process kill, power (restart/shutdown/lock/sleep),
destructive shell, installer kholna aur **admin elevation**
(`shell.run`/`app.open` mein `elevated: true`) par host ke laptop
par ijazat prompt ata hai: saaf likha hota hai kya hoga (shell
script bhi dikhti hai), "Haan, kar do" / "Nahi", 60 second jawab
na aye to mana. Controller ka `approved` flag yahan kafi nahi.

Admin kaam ke baad Windows ki **UAC** screen host ke laptop par
ati hai; host khud "Yes" dabata hai ya admin password khud
likhta hai. UAC secure desktop controller ko nazar hi nahi ata,
woh click bhi nahi kar sakta. Host mana kare to saaf error wapas
jata hai ("Host ne admin (UAC) ijazat nahi di").

## Record (log)

Host laptop par `remote-help.jsonl` (app data folder) mein har
cheez likhi jati hai: code bana (code khud kabhi nahi), controller
join, ijazat di/na di, har command ka naam + nateeja, sensitive
ijazat ke faislay, session band honay ki wajah. Typed text,
script, file content, password, screenshot kabhi log nahi hote.
Remote Help page par log nazar bhi ata hai. Aam activity log mein
bhi har command `origin: remote-help` ke saath jati hai.

## Relay par kya hai (zero-cost reuse)

Wahi ek Durable Object, koi nayi service/kharcha nahi:

- `POST /help` (host code banata hai), `POST /help/join`
  (controller code se join) — controller token se nahi, apne
  session token se chalte hain; rate limit + code burn hai.
- `POST /help/:id/payload`, `POST /help/:id/commands`,
  `GET /help/:id/results/:commandId`, `GET /help/:id`,
  `POST /help/:id/end` — Bearer session token.
- Host socket: wahi `/device/ws`, pehla message
  `{type:"help_auth", sessionId, hostToken}`; phir
  `help_payload`/`help_command`/`help_ended` relay se,
  `help_consent`/`help_result`/`help_end` host se.
- Relay envelope nahi khol sakta; origin `remote-help` aur host
  deviceId bandha check hota hai. Session **memory-only** hai:
  relay restart = sab help session band (naya code + nayi ijazat).
  Code/token relay par sirf hash mein rehte hain.

## Controller taraf

- **App panel** (Aamir ka PC): code join, ijazat ki halat,
  tasdeeqi nishan, host ki screen (tasveer par click = wahan
  click, right click bhi), auto-refresh, text likhna, Enter/Esc/
  Tab, app kholna, PowerShell command (+ admin checkbox), session
  band. Screenshot har 2 second taaza ho sakti hai; rate limit
  interactive control ke hisaab se alag bucket mein hai
  (600 command/min, 90 screenshot/min, 30 shell/min) — flood phir
  bhi nahi chalega.
- **CLI** (Muse controller): `remote-help-join --relay URL
  --code XXXX-XXXX --name Aamir`, `remote-help-send --type ...
  --params ... --task ...`, `remote-help-status`,
  `remote-help-end`. Session file `~/.pc-agent-remote-help.json`
  chmod 600.

## Sach / hadd (jo abhi proof nahi hua)

- **Asal doosre laptop par proof baqi hai.** Code + unit test
  Linux par hain (Core state machine/policy/crypto, relay logic,
  controller CLI fake relay ke saath). Windows par consent
  screen, banner, UAC elevation, screenshot click mapping aur
  asal relay par do PC ka session abhi asal mein test nahi hua.
  Yah tab hi mukammal kaha jayega jab Aamir ke PC se kisi team
  member ke laptop par asal session chale.
- Relay URL app mein pehle se bhara nahi hai (repo mein asal URL
  nahi hai). Team member ko ek dafa relay URL Remote Help page
  par likhna hoga (phir yaad rehta hai), ya installer mein
  pehle se dalna parent/Aamir ka faisla hai.
- Relay deploy bhi parent karega: naye `/help` routes ke liye
  relay dobara deploy karna hoga, warna purana relay 404 dega.
- Screen video stream nahi hai: screenshot taaza hoti rehti hai
  (2 second). Aam madad (driver/settings) ke liye kafi hai;
  tez video jaisa control nahi hai.
- Host laptop par PC Agent app khula hona chahiye aur internet
  chahiye. PC band/restart ho jaye to session khatam; restart ke
  baad host ko naya code dena hoga. Rabta (internet/relay) beech
  mein toot jaye to bhi session band ho jata hai (khud dobara
  nahi jurta) — naya code + nayi ijazat lazmi hai, taake control
  kabhi chhup kar wapas na aye.
- Koi system 100% hack-proof nahi hota. Hifazat yah hai: code
  ek-dafa ka aur chhoti muddat ka, asal ijazat host ki screen
  par, banner hamesha nazar, har action log mein, band karna
  hamesha host ke haath mein, aur session ke baad koi permanent
  access nahi rehta.
