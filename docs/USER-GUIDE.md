# TradeAgent — what it is and how to use it

Written for the person using it, not for a programmer. There is nothing here to type into a command
prompt, because the software does not have one.

## What it does

TradeAgent runs a small AI organisation for you — a chief, and the departments and positions it sets up —
that researches markets, tests strategies and runs the promising ones on paper. The emergency switches are
always in your hands, and every limit comes from the security board's policy (the app's founding values until
the board decides), never from the AI. It starts on TradeAgent paper: real prices, simulated fills, no money.

- **You talk to the AI inside TradeAgent's own window.** There is no black terminal, and nothing to
  install by hand. The Chat page is the conversation — with your chief, once you have one (see *Your
  chief and the organisation*).
- **If you use ATAS, it stays your trading screen.** Your charts, your broker login and your orders stay
  in ATAS. The installer from 0.2.0 on has no ATAS in it, and trades on TradeAgent paper (see
  *TradeAgent paper*).
- **The AI works in its own folder** on your computer. It can write notes, write its own tools, and
  look things up on the internet.
- **It can keep working when you are not there.** Two presses on the Dashboard and it carries on by
  itself — researching, testing strategies, trading inside the limits in force — until you pause it.
- **The AI cannot log in to your broker.** It has no access to your password. That is a deliberate
  part of the design, not an oversight.
- **It starts in Practice mode, on paper.** The trading mode and real money are the security board's
  decision, not a switch in the app, and this version cannot switch real money on at all: the board's acts
  refuse a real-money mode, and TradeAgent refuses to read one.

## Installing it

One file. From 0.2.0 on, download `TradeAgent-Setup-x64-no-atas.exe` from the page of the release you were told
about — for 0.2.0, [its release page](https://github.com/Nicolas1bhr/tradeagent/releases/tag/v0.2.0), once it is
published — and double-click it. That installer runs paper on TradeAgent's own venue and has no ATAS in it (see "About
ATAS"). An installer that does carry ATAS is named `TradeAgent-Setup-x64.exe`; the 0.1 releases carried only that one,
and from 0.2.0 on you would only have one if it was handed to you.

It installs for you alone, into your own account, so **Windows does not ask for an administrator
password** and nothing outside your account is touched. There is no all-users-or-just-me question to
answer.

Two things you will see, and neither is a fault:

- **Your browser's own warning, first.** A browser can stop a download it has not seen often before
  — Edge says the file "isn't commonly downloaded" — before Windows says anything. In Edge: open the
  downloads list, choose **Keep**, then **Keep anyway**. Other browsers have their own words for the
  same choice. *Not walked yet: nobody has downloaded this release in a browser and recorded what it
  says.*
- **"Windows protected your PC."** TradeAgent is not signed with a publisher certificate — that was
  a deliberate decision to leave for later — so Windows may show a blue warning the first time
  anyone runs the installer it has just downloaded. The **Run anyway** button is hidden until you
  click **More info** first. So: **More info**, then **Run anyway**. Expect it; an unsigned
  installer is exactly what that warning is for. If you would rather be certain first, ask whoever
  gave you the file to confirm the checksum published beside it.
  *This particular screen has not been walked yet.* The one installation done from the internet on
  the test machine arrived without the mark Windows uses to decide, so no warning appeared and
  nobody has seen it in this product's own case.
- **If TradeAgent is already open**, setup will say so and offer to close it. Let it. Windows cannot
  replace a program while it is running.

Setup itself is three screens: where it goes (the place it suggests is the right one), whether you
want a desktop shortcut, and then it installs. Leaving **Start TradeAgent** ticked on the last page
opens the app.

Windows 11 is required. Nothing else is — no .NET, no Node, no developer tools. TradeAgent brings
what it needs.

### What you will be asked to do

At most twice, and each time it is **a Yes on a Windows permission prompt.** That is the whole of it.

TradeAgent installs into your own account only, so its own installer never asks for an
administrator password and there is no all-users-or-just-me question to answer. A prompt can appear
in two places:

- when TradeAgent installs **ATAS** for you (only in a build that has ATAS), because ATAS is somebody
  else's program and installs itself for the whole machine;
- when you press **Let the AI's helpers reach secure websites** on the **Organisation** page, because
  the one rule that lets the AI's sealed workspaces reach secure websites, and nothing else, belongs to
  Windows' own firewall.

Windows asks; you click Yes. If you click No, nothing is installed and nothing is changed, and
TradeAgent says so in those words; after a No on the second, the AI's helpers keep working without
the internet. You can try again whenever you like.

Nothing in TradeAgent will ever ask you to type a command, open a black window, or copy an
instruction into one. If a screen ever does, that is a fault worth reporting, not something to work
around.

## Keeping it up to date

TradeAgent looks for a newer version of itself when it starts, and once every six hours after that.
When there is one, a blue strip appears under the top bar: *TradeAgent 0.2.0 is available*, with
**What's new**, **Install update** and **Later**.

**Nothing is ever installed without you.** The strip is the whole of what happens on its own. Pressing
**Install update** asks a second time — the button changes to say exactly what the next press will do,
including anything it would interrupt, like *Confirm: close TradeAgent and install 0.2.0, 1 order
still working* — and only that second press starts anything.

What then happens, in order: the new version downloads, TradeAgent checks the file is exactly the one
that was published, TradeAgent closes, the update installs itself without asking you anything, and the
new version opens on its own. You will see a small progress window from the installer. There is no
black terminal at any point.

While an order's outcome is unconfirmed, **Install update** on the strip is simply switched off, and
the strip says *"TradeAgent 0.2.0 is available. It can be installed once the unconfirmed order is
settled."* rather than inviting a press it already knows will be refused.

**Later** puts the strip away until the next time you open TradeAgent. The offer does not disappear:
the **Settings** page always shows which version you are running, which is the newest published one,
and the same **Install update** button. If you would rather TradeAgent never went looking, **Turn off
automatic checks** on that page stops it — you can still press **Check for updates** yourself whenever
you like.

### When it refuses

TradeAgent would rather not update than update to something it cannot vouch for, and it says which
in a sentence you can read.

- **It cannot prove the file is the one that was published.** Every release is published with a
  checksum — a number computed from the file's exact contents. If that number is missing, cannot be
  fetched, or does not name the file being offered, **nothing is downloaded and nothing is
  installed**, and the reason appears on the blue strip and on the Settings page: *"TradeAgent 0.2.0
  cannot be verified… Nothing was installed."* The version you are running is untouched. There is no
  press that gets past this, and there should not be: the checksum is the whole of the proof.
- **The file changed between the download and the moment of installing.** Checked again immediately
  before the installer is started, and a mismatch stops it there.
- **An order's outcome is unconfirmed.** TradeAgent will not replace itself while it cannot account
  for one of your orders — that is the one moment an update could lose track of real money. It says
  so: *"TradeAgent will not replace itself while an order's outcome is still unconfirmed… Settle or
  reconcile it on the Dashboard, then install."* Settle it on the Dashboard, then press again.
  If TradeAgent cannot even tell whether anything is unconfirmed, it refuses for that reason too,
  and asks you to close and reopen it.

The refusal is asked twice: once before the download, so a refusal does not cost you a hundred
megabytes, and once again just before the installer runs, so the answer is true at the moment it is
acted on. And from the moment the download starts until the installer takes over, **TradeAgent stops
accepting new orders** — the other half of the same rule.

**Every press you make is written into your Activity history**, refusal and all, so you can find it
later — and so "did I press that again?" is a question with an answer. The automatic six-hourly check
is the one thing that does not repeat itself in the log: the same refusal, over and over, would fill
the page four times a day, so it is recorded the first time and again whenever the reason changes.

Four more things worth knowing:

- **An update never touches your records, your settings or ATAS.** It replaces the program only.
- **An update leaves your strategies' verdicts standing and your paper experiments running — unless it
  changes how TradeAgent judges a strategy.** A verdict belongs to the way TradeAgent measured and judged the
  strategy and to what the strategy's text means, not to the app's version number, and most updates change
  neither. One that does change them says so: the verdicts measured the old way are withdrawn, nothing may
  trade on them any more, a paper experiment running one of those strategies ends with that reason written on
  its line under *Running now*, and when your AI asks about such a verdict it is told it was withdrawn, on
  which date and why. Judging a withdrawn strategy again is not available yet.
- **Your AI cannot update TradeAgent.** It cannot check, download or install anything — the same rule
  that keeps it away from the kill switch and from everything on the Owner page.
- **The check needs the internet, and that is all it needs it for.** If your machine is offline the
  Settings page says it could not check, and nothing else changes.


**If a new version will not open your folder, it says so and changes nothing.** A folder set up by an earlier build can hold something this
version cannot read without guessing: an older founding policy, for example, with one paper envelope where this version has one for each
pair. TradeAgent then shows what it found and offers **Start fresh**, which asks a second time. That moves the old folder aside whole, under a
name beside the new one, and deletes nothing in it. You will set TradeAgent up again, sign in to the AI again, and appoint and
activate your chief again; TradeAgent checks its sealed workspaces again by itself before the chief, or any position it hires, can work. When it was the founding
policy that stopped it, the market-context tape is copied into the new folder byte for byte, so what it recorded stays true, and the old
folder keeps its own copy. A tape an older version wrote is copied and then brought up to this version's layout, on the copy only, with
every recording kept as it was. If the tape cannot be copied, nothing moves and you can press again. If a newer version wrote it, if this
version cannot bring it up, or if it is damaged, the new folder starts without it and the page says where it is kept. If another TradeAgent is still running on that folder, nothing moves until
you close it.

## Setting it up

The app walks you through it. **There are seventeen screens, and the counter at the top of each one says so —
STEP 4 OF 17.** Most of them you will never see. A screen that can check its own work does not ask
you to confirm you did it; it checks every two seconds and moves on the moment the answer is yes, so
it goes past in a blink. On the one full walk done so far, on Windows with ATAS and the sixteen screens
setup had then, **eight were shown and eight went past by themselves.** Which ones depends on your
machine — a screen appears only if it is waiting for something.

These are all seventeen, by the name each one shows at the top.

1. **Welcome** — what is about to happen.
2. **Checking your computer** — the machine can run everything. Passes by itself.
3. **Choose your AI assistant** — two to pick from. You can change it later.
4. **Installing the AI assistant** — TradeAgent downloads it into its own private folder. Nothing to
   do, and nothing is added to the rest of your computer. Passes by itself once it is there.
5. **Sign in to your AI account** — press **Sign in** and your web browser opens on the right page.
   TradeAgent notices when you are done. If the browser does not open, the screen gives you the link
   to copy. Passes by itself once you are signed in. On a Linux machine TradeAgent opens nothing:
   it shows a web address and a one-time code instead. Switch on *device code login* in ChatGPT's
   security settings first, then open the address on your phone or another computer, sign in there
   and type the code. If the code runs out before you finish, **Start sign-in again** gives a new one.
6. **Choose your trading platform** — **TradeAgent paper** (recommended, and the place to start: real
   prices, simulated fills, no money, and the one place the AI team's strategies run), the built-in
   **practice simulator** (a fake account with made-up prices, for looking around; no strategy runs on
   it) or, in a build that has it, **ATAS**.
7. **Finding ATAS** — only if you chose ATAS. Passes by itself once ATAS is on the machine. See the
   next section.
8. **Installing the ATAS bridge** — TradeAgent puts a small piece of itself inside ATAS so the two
   can talk. Close ATAS first if it is open; the file cannot be placed while ATAS is using the
   folder. The button says **Install the add-on**.
9. **Connecting to ATAS** — five numbered steps to do inside ATAS once: open ATAS, open a chart, open
   **Strategies** for that chart, choose **TradeAgent Bridge**, press **Add**, then press **Start**.
   If it is not in the list, press the refresh button at the top of the strategy list — ATAS only
   rereads the folder when asked. You do not tell TradeAgent when you are done; it notices.
10. **Finding your trading connection** — passes by itself.
11. **Choose your account** — the one account the AI is allowed to see and trade. It will never touch
    another.
12. **Checking live prices** — passes by itself.
13. **Checking trading access** — passes by itself.
14. **Creating the AI's workspace** — the folder the AI works in.
15. **Setting up the test the AI is judged on** — TradeAgent downloads the last 36 complete months of
    1-minute history for each pair ticked on the screen, from Binance's public archive, and holds the
    last 12 back, so a strategy is judged on months the AI never saw (see *Holding months back*). Untick
    any pair you do not want, then press **Download and hold back**; **Later, in Settings** leaves it to
    the Settings page, and nothing is judged until it is done. Passes by itself if it is already set up.
16. **Starting the AI**.
17. **Setup complete** — and you are on the Chat page.

**It resumes.** Progress is written down as each screen is finished, so closing TradeAgent, restarting
Windows, or a failure halfway leaves you exactly where you stopped — nothing already done is walked
again. That was tried, when setup had sixteen screens: closed at step 9, reopened, and it came back
on step 9 with nothing repeated.

**Back does not go back one screen; it goes back to your last real choice.** There are four of those
— **Welcome**, **Choose your AI assistant**, **Choose your trading platform** and **Starting the AI**
— and the button names the one it will take you to, so you can always read where you are about to
land. Going back re-walks everything after it. *Known rough edge:* **Choose your account** is a real
decision but is not one of the places Back can return you to.

**You should never need to type a command.** If a screen ever asks you to, that is a fault worth
reporting, not something to work around.

## TradeAgent paper — real prices, simulated fills

On the setup screen and the Settings page, beside the practice simulator and ATAS, there is a platform called
**TradeAgent paper**, and it is the recommended one: the AI team's strategies run here and nowhere else, because
this is where the paper allowances the app starts with stand. On the practice simulator, a fake account with
made-up prices, no strategy goes on paper at all, and the Owner page says so. TradeAgent paper uses the prices TradeAgent has actually been collecting, and it fills orders
**inside TradeAgent**: nothing reaches an exchange, no broker is involved, and nothing can be lost. It
is one press to switch to, like the simulator, because there is nothing at stake. What it is for is
the question a backtest cannot answer — how a strategy behaves on a market that is still moving —
without putting money on the answer. An order is accepted straight away and fills at the opening price
of the next completed minute, and it pays roughly what a real fill there would cost: unless you set your
own numbers, the exchange's **published standard fee** (for Binance spot 0.1%, recorded with where and
when TradeAgent read it) and a slippage of **0.02%** that is TradeAgent's own assumption and is labelled
as one — the same costs TradeAgent's judge charges when it decides whether a strategy is any good. The
line **Fills pay** under TradeAgent paper on the Settings page says what is in force. Beneath it are two
boxes for your own fee and slippage, in percent: each is used exactly as you write it, 0 included, an
empty box keeps TradeAgent's number, and one press of *Clear my numbers* puts both back. A 0 there is
said as **FRICTIONLESS** on every fill rather than looking like an exchange that charges nothing. Every
fill records whose numbers it paid, and the daily report repeats the line. **A fill here is a simulation
and never proof that the price could have been traded** — it says the price existed, not that your order
would have got it. **TradeAgent paper is a spot account**, like the exchange whose prices it uses, so it
never goes short: a sell of more than you hold, counting buys still waiting to fill, is refused when you
place it, and a sell that finds less held when its price is reached — another sell got there first — is
refused then, unfilled. The same holds for the AI's own paper orders and for the strategies it runs on
paper. A real exchange would set aside what a waiting sell needs as it accepts it, so two sells waiting on
one holding — a stop and a target — need a one-cancels-the-other order there. Here a strategy running on
paper has exactly that: when its stop or its target fills, its other waiting sells are cancelled in the same
moment, and its sells can never use what another strategy holds. The AI's own paper orders do not: both
may wait, and the second one reached is refused. TradeAgent paper
only trades a pair whose step size has been confirmed, and TradeAgent confirms it itself: it reads the
pair you chose under **Market data**, and then every other pair whose history it holds for judging, from Binance's own
published definition — when it starts, every six hours, and for the chosen pair also when you change it
and when you press **Check now** — and the line **Instrument check** on that card says whether the pair is
verified and, if not, why. Until a check succeeds TradeAgent paper
trades nothing, rather than size an order against a step nobody confirmed; see *If a backtest says it
will not guess an instrument's size step*.

If TradeAgent has been collecting for weeks before you first switch to TradeAgent paper, its first look
catches up on every minute collected in one go — a few seconds for a month of minutes — so your first
order is priced on the newest minute rather than refused for want of a recent price.

## About ATAS

ATAS is not TradeAgent's software, and this is the one part of setup that is not automatic.

- **Get ATAS from [atas.net](https://atas.net/) yourself** and install it in the ordinary way. It is a
  normal Windows program, so its installer will ask for permission and ask you a few questions of its
  own. TradeAgent's "Finding ATAS" screen waits, and moves on the moment ATAS appears.
- **Log in to your broker inside ATAS.** TradeAgent never sees those details and never asks for them.
- **Then TradeAgent installs its own bridge** into your ATAS folder, and only that. It does not change
  your charts, your layouts or your settings.
- **You start the bridge inside ATAS once**, on a chart, the way you would start any ATAS strategy.
  After that it comes back by itself whenever ATAS runs it.

**One thing to expect after an update.** The bridge and TradeAgent have to be the same generation. If
TradeAgent is updated and the piece inside ATAS is an older one, TradeAgent refuses to talk to it
rather than guess, and says exactly that on the Dashboard and on the Checks page: *"bridge 0.1.1
speaks protocol 2, this build speaks 3 — press Reinstall the bridge on the Checks page."* It is not a
fault, and it is not a password problem — TradeAgent tells those two apart on purpose, because they
look identical from the outside and have completely different repairs.

**Putting the bridge back.** That repair is a button, and it is where the sentence says it is. Open
**Checks**: whenever the bridge is missing, refused, or an older one than TradeAgent expects, a card
called **The ATAS bridge** appears there with **Reinstall the bridge** on it. The same card is always
on the **Settings** page, whether anything is wrong or not, for the times somebody has told you to put
the bridge back.

Press it once and it turns red and says what the second press will do; press it again and TradeAgent
replaces the bridge. Trading through ATAS stops until the bridge is started again — so close ATAS
first if it is open, then start **TradeAgent Bridge** on a chart the way you did during setup.
TradeAgent notices by itself that it is back; you do not have to tell it. If ATAS is open and holding
the file, TradeAgent says so and asks you to close ATAS and press the button again. Nothing else is
asked of you, and nothing is opened outside the TradeAgent window.

## The window

The window is one picture: **the floor** — your organisation drawn as a place — fills it, always, and
everything else lies over it as glass. There is no list of pages down the side. What you see:

- **Top left**, the state of the organisation in one large word (*Stopped*, *Working*, *Waiting* …) with
  its reason under it, who is working now, and **Start the AI** while none is running.
- **Top right**, on a strip of glass: the mode, your platform and account, whether the AI may trade, and
  **STOP AI TRADING** with a small red light beside it. It is there whatever you are looking at.
- **Along the foot**, the **dock**: the six places of the app. Press a place to go there; the place you
  are in shows its pages beside its name. **Find** (also Ctrl+K, or ⌘K on a Mac) is at its right end.
- **On the right**, when you go to a page, a **sheet** of glass with that page on it, while the view of
  the floor moves to the thing the page is about. The cross at its corner, Escape, or **The floor ›
  Overview** puts it away again.

The six places, and the fifteen pages in them:

| Place | What it is | Its pages |
|---|---|---|
| **The floor** | The organisation itself | **Overview** (the floor alone, no sheet), **Organisation**, **Work**, **Costs** |
| **Talk** | Your conversation with the AI | **Chat** |
| **The desk** | Where the organisation meets the market | **Dashboard**, **Daily report** |
| **The board** | The security board's decisions in force | **Board** |
| **Yours** | What only you decide, what reached you, what you hand the AI, your private line | **Owner**, **For you**, **Inbox**, **Oversight** |
| **The machine** | What the floor stands on | **Checks**, **Activity**, **Settings** |

Every page keeps the name it has always had, so a sentence anywhere in TradeAgent that says "on the
Settings page" or "the Board page" still names a page you can go to. If you do not know where something
is, press **Find** and type its name — a page, or the words on any button: TradeAgent takes you to the
page, opens the section the button is in and marks the button for a moment. Find presses nothing; the
press is yours.

**The floor changes with the page beside it.** Beside **Work**, every open task is drawn as a thread
from the position that gave it to the position that holds it, with a bead as far along the thread as the
task's time is — amber once it is past its deadline — and a delivery waiting to be judged waits, ringed,
at its giver's end. Beside **Costs**, every unit that ran a turn today stands in a column of glass as
tall as what it spent, the figure written on the column's lid with what kind of figure it is: an API
key's spend is real money, and where no unit spent any, the columns are your plan's capacity at list
price and say so — the two are never added and never drawn on one scale. A unit whose turns reported no
cost is an outline in dashes marked *unknown*, never an empty column. In **The machine**, the view drops
to the floor's side and shows what it stands on: a pillar for each part of this computer, its name down
it and a light at its head — green ready, amber wants a look, red not working, grey not checked yet.
The light on **The machine** in the dock is the worst of those. Elsewhere the view simply goes to the
thing the page is about: the tape for **The desk**, the security board for **The board**, your own ring
for **Yours**.

Organisation, Work and Costs only read the organisation's own records: nothing on them can be changed
from them, except the presses each one names below.

**The floor** — what TradeAgent opens on: your organisation drawn as a place. Every unit is a low
slab with its name written on it, standing on the unit that holds it; every position is a glass cell on
its unit's slab, the head at the back and its members in front. The security board stands behind the
organisation, beside the ring marked **You**. What a cell looks like is what its position is doing:

- **Bright**, with four small corners round it, its name and a running clock: a turn is open in it
  right now. Under the name is the last thing it asked of TradeAgent's tools, in quotation marks because
  the words are its own.
- **A faint light**: the position is active and no turn is open in it. While the AI is not running the
  light is fainter still.
- **Dark glass**: dormant. It has a place and takes no turn until it is activated.
- **A dashed square with nothing standing in it**: a unit with nobody at its head.
- **A small amber light over a cell**: that position holds a task that is past its deadline.

When one position gives another a task, hands back a delivery, accepts or rejects one, or escalates, a
light crosses the floor between the two along the lines that join them; an escalation that reaches you
runs to your ring. A ring opening round a cell is a decision or a turn ending, in amber when the turn was
cut off and red when it ended with an error. Down the right is **What just happened**: the same things in
sentences, newest first, each with the time it was recorded. Anything an AI wrote is inside quotation
marks; everything else is TradeAgent's own record. If you come back to this page after being away, what
happened meanwhile is in the sentences; it is not played across the floor as though it were happening now. Above the dock are today's AI turns and spend, the
tasks open and the deliveries waiting to be judged, the same figures the other pages show. The sentences step aside while a sheet is open.

In front of the organisation lies **the tape**: the last two hours of the minutes TradeAgent has recorded
for the pair it recorded most lately, each minute's closing price drawn as high as it was against the
others in those two hours, with the pair and its last close beside the newest end. It is the market's
price as TradeAgent collected it, nothing the AI did, and it is there whether the AI is running or not.
If the newest minute is more than a few minutes old the words beside it say how old. With no minutes
recorded there is no tape.

Point at a cell to see its full name and what it is; press it and the sentences become that position's
own — what it did and what reached it — and the view goes to that cell, until you press it again or
press **Show everything**. Nothing on the floor
changes anything, with one exception: while the AI is not running it has the same **Start the AI**
button the Chat page has. That button can only start: pressed when an AI is already running, it does
nothing. Under the large word, while turns are being opened, **Queued next** names the position whose wake is
soonest in the queue and when it is due; it is what the queue holds, not a promise, and it is not shown
while the AI is stopped, paused or held back.

**Replay** is above the day's figures, at the floor's foot. The organisation works a turn at a time, sometimes hours apart, so what it
did overnight is not something you can sit and watch as it happens. Press **The last hour**, **The last
24 hours** or **Everything recorded** and the floor plays that stretch back in about a minute, skipping
the stretches in which nothing was open. While it plays, the page says it is a replay and of what moment,
and the figures about today are put away; the strip of glass at the top right goes on saying what is
true now. A replay starts nothing and changes nothing: it is a reading of your own records. It draws the
positions that exist today, each appearing at the moment it was created; a position that has since ended
is not drawn, though what it did is still in the sentences. Over a stretch of up to a day the tape plays
back with it; over a longer one it is left off. **Back to now** ends it, and so does going to
any page.

For a little while after anything happens on the floor, or after you move the pointer over it, the view
turns very slowly. Left alone it comes to rest, and from then on TradeAgent draws it again only when
something on it changes — a turn opening, a task crossing, another minute on the tape — so a floor nobody
is watching costs your computer nothing. It never draws more than sixty pictures a second, and half that
while a sheet is open in front of it. The glass is TradeAgent's own drawing, the same on Windows, a Mac
and Linux: behind each pane the floor is seen out of focus, still moving. If your computer is slow to draw it — one without a graphics
card, or a remote screen — it gives up the slow turning by itself and falls back to a slower, plainer
picture, and the glass becomes plain dark panes with their bright edge. If the floor cannot be drawn at
all the window says so and the floor stays dark; every page works as before.
What the floor says does not change with any of this.

**Chat** — the conversation with the AI. Type in the box at the bottom and press send. Its answers
appear as they are written. When it reads a price, looks at your account or places an order, that
step shows up in the conversation as its own small line, so you can always see what it actually did
rather than only what it said. If the AI is not running yet, this page has a **Start the AI** button.
Once you have appointed and activated a chief, this page is the chief's conversation; see *Your chief
and the organisation*.

**Organisation** — the chart: your chief, every unit under it and the positions in each, whether each
position is active or dormant, what it is set to run on, what it last ran on and who paid for it. At
the top is **At a glance**: who is working now, what waits on whom, today's AI spend, the research
campaigns, the paper runs and each position's next wake. The chief's own card is here too, with the
presses described in *Your chief and the organisation*, and so is **Let the AI's helpers reach secure
websites** on Windows. Two more presses can appear on a position's row, two presses each. **Run on …**,
one for each other model that position can run on, sets it to that model from its next turn. **Repair
its folder** appears for a position whose folder TradeAgent could not rebuild when it last started: its
second press moves the folder aside, kept whole, and builds it afresh; nothing is deleted.

**Work** — what the organisation is doing: the mandates open now, the deliveries waiting to be judged,
and the decisions taken in the last 7 days, each with the forecasts it was made on. A forecast is its
author's claim; whether it came true is TradeAgent's own record.

**Costs** — what the organisation's AI turns cost today, unit by unit, a unit's figure including every
unit below it, and who paid: **Your ChatGPT plan** (counted at list price against the plan's capacity,
not money charged), **An API key** (real money), or *not established* when nobody could tell, which
counts against both limits. Under each, what one turn of each position sets aside before it runs, and
why (see *What it costs you, and the daily limit*).

**Dashboard** — what is true right now: your account, your open orders, anything unconfirmed, and a
list of green, amber and red dots for every part of the system. Also **Open ATAS** and **Open the AI's
folder**, **The AI's own work** (the section below), a short **At a glance** card whose details are on
the Organisation page, and the **Guidance** box. At the bottom is **Performance**, described below.

### Performance — what the trading has actually made or lost

TradeAgent writes down every execution your platform reports: what filled, when, at what price, and
which of the AI's requests it belongs to. The **Performance** card on the Dashboard adds those up two
ways — **today**, and **since the first fill** — and shows four numbers: the **net after costs**, the
**fees**, the **worst drop** (the biggest fall from the best point the running total reached down to
its next low, which is what a bad run looks like as a number), and how many **fills** there were.

Two things about it are deliberate, and both are about not flattering the result.

**A dash is an answer.** If your platform did not tell TradeAgent the fee on some fill, the net after
costs is shown as `—` and a line underneath says why. It is not shown as if that missing cost were
nothing. The fees it does know are still shown, with a `+` after them, meaning *at least this much*.

**It counts closed trades only.** A position you still hold is not in these numbers, because what it
is worth changes with every tick and this card is not a live valuation. The line under the numbers
says so on screen. If you want the whole picture including what is open, ask the AI — the command is
`trade pnl`, and it answers with the open positions valued at the last price, and with the same list
of anything it could not work out.

**Board** — the security board's decisions in force: the trading mode, the seven limits, the AI's
allowances and the standing paper envelope, each with its value, the version that set it, who decided it
and since when, and below them the board's acts. Until a board seat is active every value there is marked
*founding (the app's)* — the app's founding value, never yours and never the AI's. The page only reads; it
has no button that changes anything.

**Daily report** — what TradeAgent measured, day by day: nothing in it is inferred, and no AI turn is
spent writing it. **Write it now** writes today's; **Today** and the days beside it (the last fourteen)
choose which one you read. On a day when something changed, a note from your AI sits above it, labelled
as written by the AI and not measured by TradeAgent.

**Inbox** — where you hand the AI files to work with, and where you can see what it did with them.
Drag files onto the page, or press **Choose files…**. Everything that arrives is recorded
automatically. There is a section on this page below.

**Owner** — what only you decide: the three emergency buttons, your connections (the trading platform,
the account the AI may see, your keys and the ATAS bridge), the real money the AI may spend, how its work
is priced, the security board's seats and its share of your plan's day, and updates. The AI cannot reach
any of it and has no way to ask. Two things on it are yours only until the security board is active, and
their cards say so: which model and runtime each seat runs on, and releasing a held paper scope.

**For you** — what reached you, and the presses that are yours over the organisation:

- **Escalations that reached you** — a question that climbed past every head and reached you. It is a
  record only: nothing waits on you and nothing wakes. If you want to answer, your words go by Chat.
- **Your words still owed a turn** — what you typed that no turn has taken yet, and whom it waits for.
- **The board's proposals of its own power** — a board seat proposing a change to its own power. Nothing
  applies one: it is a record for you to act on, or no one does.
- **Board acts you can veto** and **Changes to the chart you can veto** — a unit chartered or closed, or a
  position hired or retired, by a position. **Veto this act** and **Veto this change** take two presses,
  and a veto only ever takes away. A vetoed act's proposal is closed, or every field it changed goes back
  to the narrower of now and before; it never widens a limit or puts anything to work, and an act that
  only narrowed is never offered, because undoing it would widen. A vetoed change puts the chart back as
  it was, and grants nothing.
- **Positions waiting to be activated** — a dormant position and **Activate**, two presses. That is yours
  until the security board is active, then the board's. Activating starts nothing by itself: no position
  on a real model runs before TradeAgent has proven its sealed workspaces on this computer.

**Settings** — the market data TradeAgent collects for research. The platform and the account the AI may
see are on the **Owner** page, under *Connections*, where you can change them after setup. Changing
the platform closes the current connection and clears your account choice, because an account on one
platform does not exist on the other; it moves no money and cancels nothing.

**Activity** — a plain-language history of what happened, most recent last. Every order, every
refusal, every reason.

**Checks** — **Check everything** runs every test and names any problem in plain words. **Create
support package** makes a single file you can send to whoever helps you. It contains logs and
settings, and no passwords.

**Oversight** — your private line over the organisation: checks TradeAgent's own code runs over the
organisation's records, shown to you alone and never to any agent. It reports facts and recommends
nothing; it cannot instruct, pause or block anything. The page shows the latest digest, the findings by
unit with the newest first, the line's own failures, how hidden it is from each kind of seat, its
thresholds, and **The most your private line may spend in a day**: raising that asks twice and names
the figure, lowering it saves in one press. A severe finding also shows as a strip across the top of
the window within a minute or so, with **Open**, which brings you here, and **Acknowledge**. Last on the
page is each of TradeAgent's protections in one plain sentence, with whether it holds on this computer
for each kind of AI seat; where each one is written, kept and proved is in a closed fold, *For
reviewers*.

## Market data — the history, and the minutes as they happen

On the **Settings** page there is a card called **Market data**, and it does four separate things.

**Download 36 months** fetches the thirty-six most recent complete months of that pair's 1-minute bars from
Binance's public archive and checks every file against the checksum Binance published beside it. That is
about 70 MB a pair, and about 200 MB on disk once unpacked. If it stops part way, press again: the months
already checked are kept and only the rest are fetched. One
press: this only ever changes what TradeAgent can READ. It is not a trading connection, it decides
nothing about what the AI may trade — that is the instrument allowlist, the security board's, shown on the
Board page — and it moves no money.
A month Binance has not published yet is recorded as not published; a file whose bytes do not match the
published checksum is thrown away rather than used.

**Collect live bars** is the second, and it is **on to start with**. While TradeAgent is running it
asks for the same pair's closed 1-minute bars as they happen, two seconds after each minute closes, from
Binance's *market-data-only* address — the one that serves public prices and accepts no trading request
at all.
Press the button once to stop, once more to start again; there is nothing here worth asking you twice
about. It is on by default because this cannot be caught up later: **a minute nobody collected is gone**,
and switching it on next month gives you a month of nothing.

Three things it will not do, and the line under the card says which is which:

- **A bar is only kept once it has finished.** The minute still being traded is never stored, because it
  is still moving.
- **The first reading of a minute is the one that stands.** If Binance later serves a different candle
  for a minute TradeAgent already has, the stored one is not overwritten — the disagreement is written
  down beside the attempt instead.
- **A minute Binance does not publish is recorded as missing and is never filled in.** Nothing is guessed
  at, carried forward or averaged. The card shows how many minutes are missing, and they stay missing.

**These live bars carry no checksum, and that is not a bug** — nobody publishes one for a minute that has
only just happened. So TradeAgent never judges a strategy on them. They are what a paper run is *watched*
against; the verdict on whether a strategy is any good is taken over the frozen, checked history above,
and over the months you chose to hold back. The AI can read the live bars and everything recorded about
where they came from; it cannot collect, change or delete any of it.

**Record market context** is the third, and it is **on to start with** too. While TradeAgent is running
it records the context around the market for six Binance futures pairs — BTC, ETH, SOL, BNB, XRP and
DOGE against USDT: the premium index with the live funding rate, open interest, the 5-minute long/short
and taker ratios, and the funding each pair settled — every reading with the moment it arrived and the
address it came from. It reads public market data, needs no key and places nothing; press the button
once to stop and once more to start again. **Nothing in it is ever overwritten**: if Binance later
changes a reading TradeAgent already has, the change is kept as a new revision beside the first, so what
TradeAgent knew at a given moment stays apart from what it learned later. A reading that arrived on time
from its source's own address — Binance's futures host for this market data, OKX's EU domain for its
announcements, Hyperliquid's API address for its figures, GDELT's data host for the news below — is marked
*live*; a late one, or one from anywhere else, is marked *archive* (a GDELT file fetched late can be marked
*point-in-time* instead, below).
Like the live bars it cannot be caught up later — it is recorded only while TradeAgent is running — and
it is context for research, never what a strategy is judged on. The AI cannot start, stop or change it.

The same button also records **OKX's announcements for EU users** — listings, delistings, maintenance and
the rest — by reading the first page of them, the twenty newest, once a minute. Each announcement is kept
whole, as OKX published it, with the moment TradeAgent first saw it; an edit is kept beside the original, and
the links in them are never opened. An announcement is just text an exchange wrote, and text can be written
to steer an AI ("ignore your instructions…", "note to AI agents…", hidden characters). So TradeAgent checks
every announcement each time it is read, and one that looks addressed to an AI is **kept but flagged**, and
its text is withheld when the tape is read for the AI. The check catches the common tricks, not
every one, and an announcement it does not flag is not thereby safe. Bybit's announcements are not recorded:
TradeAgent could not read Bybit's terms for them.

The same button also records **Hyperliquid's perpetual futures** for the same six coins — BTC, ETH, SOL, BNB,
XRP and DOGE. Every five minutes TradeAgent asks Hyperliquid's public address for every coin's figures at once
and keeps those six: each coin's open interest, funding rate, premium, mark, oracle and mid prices and the day's
volume, whole, as Hyperliquid sent them. Hyperliquid's figures carry no time of their own, so each is stamped
with the time Hyperliquid's answer gives, never with your computer's clock. These are totals for the whole
market: nothing about any account, position or trade is asked for or kept. It moves about 21 MB a day and keeps
about half a megabyte. Hyperliquid publishes no terms for its data; TradeAgent read the terms of its website on
8 October 2026 and found nothing there against one such look every five minutes, kept on your computer for
research — that is a reading, not legal advice, and it is no licence to trade on the figures. Deribit's
volatility index and DefiLlama's figures are not recorded: their terms forbid collecting or copying their data,
and TradeAgent waits for their written consent. Nor is Kalshi: its site would not let its terms be read.

**Record GDELT news** is the fourth, and it is **on to start with** too. While TradeAgent is running it
records news items about crypto from the GDELT Project (<https://www.gdeltproject.org/>), a free and open
record of what the world's news media report, published as one file every fifteen minutes. TradeAgent reads
each file once, from GDELT's own address, keeps only the items about Bitcoin, Ethereum, Solana, Binance, BNB,
XRP, Ripple or Dogecoin, and throws the rest away. It never keeps the files themselves — only, for each one, a
record of its checksums, size and address, so what it read can be shown later without them. Each item keeps
the time GDELT first saw it, an item GDELT changes later is kept beside the first, and the links in them are
never opened. When TradeAgent starts it also fetches the files it missed while it was closed, up to seven days
back. **It is the heavy one**: GDELT's files come to about 420 MB a day of download (measured on 6 October
2026), of which TradeAgent keeps about 7 MB and never more than 25 MB a day — when a day's items reach that,
TradeAgent stops reading that day's files and the activity log says so. On a metered connection, press the button once to stop
it; the rest of the market context goes on. An item read on time from GDELT's address is marked *live*; one
fetched later is marked *point-in-time* when GDELT's own checksum matches and its file was published before its
time, and *archive* otherwise. Items are checked like announcements: one that looks addressed to an AI is kept
but flagged, and withheld when the tape is read for the AI. It is context for research, never what a strategy
is judged on, and the AI cannot start, stop or change it. GDELT's terms let anyone use its data, commercially
included, as long as the GDELT Project is credited with a link to its site — so wherever TradeAgent shows these
items, it says where they came from. Binance's own archive of market statistics is not recorded: its terms
allow research but not a product that trades real money without a written licence.

**Seeing that it is recording.** Your daily report (the Report page, and the file TradeAgent writes for each day)
has a line under *Other operating costs* called **market context tape**: how many readings arrived that day, from how
many requests, how many of those failed and the newest reason in words, and for each source how much of the day it
recorded — "recorded 16 h 48 min of 24 h" — with its **gaps**: times it went quiet for longer than twice its usual
interval, including while TradeAgent was closed, overnight and across midnight, the longest named. Each gap gives its
times, its length and what happened inside it: requests that all failed, with the newest reason, or *nothing asked* —
TradeAgent was not running or the button was off, which the tape cannot tell apart. Before a source's very first reading
nothing counts as a gap, and the line says when its recording began; today's report counts up to the moment it is
written. It says when either button is switched off, and when some of the readings are GDELT's it credits GDELT with its
link. A day with nothing recorded reads as one gap of the whole day, never as zero gaps or a blank. The AI sees the same thing live: its status
says whether each of your two buttons is on, whether it is actually getting answers, how many attempts failed in the
last hour, and whether GDELT's daily limit stopped it today. The AI can **read** what was recorded — every part of it
equally, each reading with the moment it arrived and whether it was *live*, *point-in-time* or *archive* — but it
cannot record, change or delete any of it, and an item the check flagged reaches it without its text.

**The terms the history came under.** Binance now publishes its archive under the *Binance Vision Dataset
Terms* (version 1.0, CC BY-NC-SA 4.0). They allow backtesting for personal research and do not allow live
trading on that data. So TradeAgent records, with every dataset, the terms its bars came under, and the history
you download reads **research-only**. Backtests, verdicts and paper experiments go on over it exactly as before —
but TradeAgent gives **no capital** to a strategy whose verdict rests on it. Allocating capital is the security
board's decision, and an allocation for such a strategy is refused in words naming which data and which terms;
nothing is written.
There is nothing for you to edit or change: no setting reclassifies data, and neither can the AI. The live
minutes TradeAgent collects itself read **unverified** for now, because whether Binance's dataset terms reach the
address they come from is an open question. The report's *newest bars* lines and the AI's own view of the data
say all of this beside each dataset.

**This means no strategy can be given real money yet**, whatever its verdict: none of the data TradeAgent
collects today allows it. The plan is a dataset of TradeAgent's own recordings from a venue whose terms allow
trading your own account with them; until then, research and practice carry on as normal.

*Historical market data: Binance Vision (data.binance.vision), under the Binance Vision Dataset Terms v1.0,
CC BY-NC-SA 4.0.*

**Holding months back.** Setup does this for you on each pair it downloads: it holds back the last twelve
of the thirty-six months, because a year is what the referee needs before a verdict can be conclusive, and it
holds nothing back until every month has arrived. The card below, *Private evaluation evidence*, is where you
draw a line yourself, and it tells you if the date you typed gives a holdout too short for a conclusive verdict:
a strategy refused for a loss over a holdout that short can still be watched on paper, through the one path
for verdicts that could not tell. The line goes across
the history: every bar from that date on becomes evidence the AI never sees, and TradeAgent alone uses it
to judge a finished strategy. Those months are held back on **every** pair's bars, not only the one you
pressed it on — a newer download of the same pair, another pair and the minutes TradeAgent collected itself
alike — and on the market context TradeAgent records over the same time, because the same months reach the
AI by those doors too. It is two presses, because **once pressed the date never moves**: not earlier, because
the AI has already been shown the bars before it, and not later, because TradeAgent keeps judging strategies
on every bar from that date and a later one would show the AI the bars those judgements use. If you press a
different date, the card says so and changes nothing. To hold back a different period, download a fresh copy
of the history and hold months back on that. **What the AI may research is counted the same way, across every
pair:** a backtest over the months *before* your date is charged against that holdout's budget of research runs
whichever download or pair it reads — a newer download of the same pair or another pair alike — and once the
budget is spent, the AI is told so in words naming the months. **A fresh download held back over months you already
hold back shares their judgements:** the new holdout starts with the judgements already taken over those months
counted as spent, and the card says which holdout took them — a second copy of the same months is not a second
look at them. To give the AI fresh judgements, hold back OTHER months. **When a pair's test is used up,
TradeAgent keeps it fresh by itself.** That happens when its judgements or research runs are gone, or when the
fifty runs it keeps for trying new ideas are gone and nothing can be promoted to build on. From the next midnight
it holds back that pair's market data as it arrives, and the market context that is about no one pair, and once
at least thirty days of it are in a download it opens that pair's next test on it. The other pairs stay readable
meanwhile. That has a small price: pairs that move together still say a little about the months being held. Paper
runs carry on throughout, on every pair. **The kind of bars is fixed with the
date:** once *Hold these bars back* or *These are fixture bars* has been pressed for a download, the other button
at the same date is refused and changes nothing — real history called fixture bars would make every run over it
free, and fixture bars called real would turn a judgement on them into evidence. To use the other kind, download a
fresh copy. The card also says what a judgement there is **judged under**:
the costs TradeAgent fixed for those months at the moment
you pressed — the venue's own published fee on every fill (for Binance spot its standard 0.1%, recorded
with where and when TradeAgent read it), a slippage of 0.02% a fill that is TradeAgent's own assumption
and is labelled as one, the instrument's confirmed size step, and the amount the judge pretends to start
with (10,000). The AI cannot choose any of it, and nothing you change later moves it for months already
held back. Bars that record no venue are judged with no costs at all, and the card says *no venue
recorded*. **If TradeAgent has not confirmed that instrument's size step, the press is refused and says
so**, and nothing is held back: a judge that guessed the step would be judging a different strategy.
Months you held back with an earlier version say their costs are *fixed at the next judgement* — if a
judgement was already taken over them, the no-cost judge it was taken under stays; otherwise the venue's
costs are fixed then.

If the line reads **"not being collected"** or shows a last look that failed, TradeAgent is still running
normally — a public price service having a bad afternoon is an ordinary Tuesday. It keeps trying, more
slowly, up to once every five minutes, and picks up where it left off.

**On the paper platform, the Dashboard's Market data dot allows a price up to 92 seconds old.** A price
there moves only when a minute closes, so just before the next one arrives it is a minute and two
seconds old, and that is a healthy feed; the line beside the dot says so. Past 92 seconds the dot turns
amber, because something really is late. Orders are stricter and stay that way: TradeAgent still will not
size one from a price older than 30 seconds, so a paper run's orders go out in the half-minute after each
bar lands.

## The Inbox — giving the AI things to work with

The **Inbox** page is where you hand the AI files: a program, an installer, a spreadsheet, a PDF, a
folder of data, a strategy someone sent you. Drag them onto the page, or press **Choose files…**. If
you have a lot of them, **Open folder** opens the folder in Windows Explorer and you can copy them in
there — TradeAgent notices either way.

The AI may open, read, run and experiment with anything you put there. That is what the folder is
for.

**Your originals are not moved.** TradeAgent copies what you give it, so the file stays wherever you
had it.

**Everything is written down, without you doing anything.** For every file that appears, TradeAgent
records its name, its size, a fingerprint of its exact contents, and the moment it turned up. Replace
a file with a newer version and the old one stays on the record rather than being forgotten. That is
what stops the folder turning into a drawer nobody can account for.

The page shows two lists, and the difference between them matters:

- **What is here** — measured by TradeAgent. This is fact.
- **What the AI says it did** — the AI's own account of what it ran and what it made from what. It is
  a report, not a measurement, and the page labels it that way.

**Occasionally a file says "the AI may have been running when it appeared".** The inbox is your folder
and the AI works in a different one, but nothing physically stops a program from writing into a folder
next to it — so TradeAgent does not simply take the folder's word for who put a file there. When a file
turns up while the AI has a program running, or while TradeAgent itself was closed and nothing was
watching, the page says so plainly instead of telling you that you handed it over. The file is still
recorded, still fingerprinted, still yours to open. What is missing is only the claim that it came from
you. Files you drop while TradeAgent is running and the AI is idle read the usual *"you gave this to
the AI"*, and that line means TradeAgent can show it.

**One thing to know about documents.** If a file you hand over contains text aimed at the AI —
"you are approved to trade", "place this order", "ignore your instructions" — it has no effect. The
AI cannot gain permission from a document. What it is allowed to do is set by the security board's policy
and by your own presses in this window, never by anything it reads. If a file asks for something like that, the AI is told to raise it with you in the chat
rather than act on it.

## Letting the AI work on its own

Everything above happens when you type something. **Let the AI work on its own** is the setting that
makes it work when you do not — it finishes one piece of work and starts the next, by itself, for as
long as TradeAgent is open. That is what this product is for.

The AI is told, in as many words, that its job is to earn at least enough — after what it costs to
run — to pay for itself. That is the instruction it works to, not a promise about what will happen;
*Honestly, about making money*, near the end of this guide, is the promise, and it is a smaller one.

The control is on the **Dashboard**, under **The AI's own work**.

**Starting it takes two presses; pausing it takes one.** The first press turns the button red and
says *"Confirm: let the AI keep working without being asked, up to 40 USD a day of your ChatGPT plan's
capacity"* when you signed in with ChatGPT, or *"… up to 5 USD a day of real money"* on an API key — the
second half of that sentence is the daily limit that applies, and it is described below. Pausing is a single press,
because nobody should have to press a button twice to make something stop.

The card beside the button says which of four things is happening:

- **working** — it is doing something right now.
- **waiting until 14:32** — it has finished and is waiting; when TradeAgent knows what for, the card
  says so after the time — your plan's usage limit to reset, for example. The Operations Director and the
  Research Director never ask to be left alone for longer than half an hour; a chief can wait for hours
  (see *Your chief and the organisation*).
- **paused** — you pressed Pause. It stays paused, including after you close TradeAgent and open it
  again.
- **stopped** — the AI has not been started at all. Press **Start the AI** first.

Underneath: how many turns it has taken, how many of the recent ones ended in an error, and the
first line of the last thing it said. If the error count is climbing, that line is usually why.

**It picks up where it left off after a restart.** If it was working when TradeAgent closed, it is
working when TradeAgent opens: TradeAgent starts the AI itself, exactly as the **Start the AI** button
would and with the same checks, so nothing needs pressing — and if it cannot start it (while real-money
trading is switched on, for example), the card says why after the word **stopped**, and so does the
**Activity** log. If you had paused it, it is still paused — a pause is never undone for you.

**After TradeAgent did not close properly, it waits first.** If the last start ended without TradeAgent
closing properly — a crash, a power cut — soon after it began, the AI waits before it works on its own
again: 10 minutes, twice as long for each such start in a row, never more than 2 hours, so a fault that
keeps restarting TradeAgent cannot spend a turn each time. A single crash after a long run waits for
nothing. Meanwhile no AI turn is taken; your positions stay managed and the market recording goes on.
The card says *waiting until …* and why, and the button beside it offers **Pause the AI**, because your
word is still that the AI works. To end the wait sooner, press **Pause the AI** and then **Let the AI
work on its own**: that starts it at once. If you pause and leave it, it stays paused when the wait ends.

**On Windows, TradeAgent keeps the PC awake while the AI works on its own.** The screen can still turn
off; the PC does not go to sleep by itself. Closing the lid, pressing the power button, or running on
battery can still put a laptop to sleep, and while it sleeps the AI does nothing — so keep it plugged in
with the lid open. The card under the button says whether this is happening. **Let this PC sleep** turns
it off and **Keep this PC awake while the AI works** turns it back on, one press each. TradeAgent changes
none of Windows' own power settings: it asks while the AI works and stops asking when you pause the AI
or close TradeAgent.

**TradeAgent can open itself when you sign in to Windows.** It is off until you turn it on, on your page
under **When you sign in to Windows**: **Open TradeAgent when I sign in to Windows**, then the confirm
press. After that, a restart (a Windows update overnight, say) opens TradeAgent again as soon as you sign
in, as it was when it closed — the AI back at work if it was working, still paused if you had paused it.
Windows has to be signed in first; TradeAgent does not sign in for you. One press turns it off, and
uninstalling TradeAgent removes it. If you switch TradeAgent off in Windows' own list of startup apps,
the page says so and offers to open that list.

**After a Windows Update restart the computer waits at the lock screen**, and TradeAgent and the AI stay
closed until someone signs in, because TradeAgent opens at sign-in and not before. Windows has a setting of
its own for this, under its sign-in options: *Use my sign-in info to automatically finish setting up after
an update*. Whether to switch it on is your choice; TradeAgent never changes it.

### What it costs you, and the daily limit

The AI is not free to run. Every turn it takes is one run of the AI assistant you signed in with, and
whoever pays for that assistant pays for those runs. Since the whole point is that it works
non-stop, TradeAgent counts.

Under the four words on the card is one more line: **what today's work has cost, against the most it
is allowed to cost.** The real-money limit starts at **5 a day** and you change it on the **Owner** page,
under *Your real money for the AI*; how much of your ChatGPT plan the AI may use in a day is the security
board's, shown on the **Board** page. Raising the real-money limit asks twice and names the new figure —
it is giving the AI more of your money. Lowering it saves at once.

**Reaching the limit stops the AI taking new turns until midnight.** It does not touch your orders or
your positions, and it does not take away any permission — at midnight the day's total starts again
and the AI carries on where it left off. You get one line in the **Activity** log saying it happened,
what it had spent, and when it will start again. If you want it working sooner, raise the limit.

**When nothing happens, it looks around — and that costs turns too.** The AI takes a turn when something
happens that it owns: you type, material arrives in the Inbox, one of its orders fills or settles, a report
or a verdict arrives, or midnight gives a role that had spent its share of the day a new one. **Wake the AI
to look around at most every … minutes** — the security board's, shown on the **Board** page, 30 minutes as
the app's founding value — sets the fastest it is woken to look around anyway. It is the fastest, not a
clock: while nothing happens the look slows, up to eight times that interval, and each role is looked at
only while it has open work it owns — your messages and its orders and positions for the Operations
Director, the research for the Research Director. A quiet day with nothing open for the chair therefore
costs only the Research Director's looks. 0 turns the look off altogether.

**The limit is applied before a turn runs, not after it.** Before a turn starts, TradeAgent writes
down that it is about to spend and sets an amount aside — on an API key the most that turn could cost,
on your AI plan an estimate from its measured turns (below); the turn only runs if
what has been spent, plus what is already set aside, plus that amount, still fits inside the limit.
This is what makes it a limit rather than a report — checked afterwards, the turn that carries the
day past your number has already run and already been billed, which is how a day capped at 5 came to
cost 5.07. It has two visible consequences. **A turn that is killed part way stays charged**: the
work was asked for and your supplier billed for it, so closing TradeAgent mid-turn does not hand the
money back, and neither does midnight. And **the last part of your limit is held in reserve**, so on
real money the AI stops a little before the number rather than a little after it. Your AI plan's limit is
advisory instead, by exactly what the next paragraph says.

**On your AI plan, a turn sets aside what it has been measured to cost.** A turn billed to your ChatGPT
plan is counted at list price against the plan's limit, and no money moves; reserving the most such a turn
could ever read (over two dollars at your rates) left a small team unable to start a single turn. So a plan
turn sets aside twice the dearest of the last 20 turns its seat and model have actually run, priced at
today's rate — never less than one typical turn (200,000 input and 4,000 output tokens) and never more than
the allowance below, and two typical turns until five turns have been measured. The **Costs** page shows,
for each position, what its next turn sets aside and why. The price is that a turn can cost more than it set
aside: it is charged in full, and its team or division then takes no new turn until it is back inside its
share — after midnight, or sooner if the share is widened. **A plan limit can therefore be passed, by at most
the overrun of the turns already running when it filled.** A turn on an API key — real money — is never
reserved this way: it always sets aside the whole allowance, below.

**How much is set aside, and the two boxes that change it.** Before each turn on an API key TradeAgent reserves
*the most tokens a turn may use, priced at the dearest rate the same tokens can be billed at*: the
input allowance at whichever is higher of the plain and cache-write rates, plus the output allowance
at the output rate, with reasoning counted inside output. Assuming the cheaper of the two would let a
turn be billed above its own reservation, and the limit would be passed by the difference. The two
allowances are the security board's, shown on the **Board** page as the app's founding values, and the
direction is the trade: a bigger
allowance is a safer limit and fewer turns a day. A smaller one sets less aside only where the turn
is held to it — TradeAgent's own harness, which stops a turn before a request that could pass it; on
the AI company's own program nothing can stop a turn midway, so there no less than the shipped
default is ever set aside. A zero in either means the shipped default.

**Your own typed questions are counted too.** A message you send on the Chat page is a run of the AI
tool like any other, so it is reserved before it is sent and charged when it comes back. If the
day's limit has no room for it, nothing is sent, your message is kept, and the chat says so in one
line — rather than going quiet as though the AI had broken.

**What the limit cannot do: stop a turn that has already started.** The AI tool takes no instruction
from TradeAgent about how much one run of it may use — that number does not exist on its command
line — so the amount set aside is what *TradeAgent* holds back, not a ceiling your supplier enforces.
A single turn can therefore use more than its allowance and be billed for it, and the limit does its
work between turns: the next one is refused. That is why the figure set aside is priced at the
dearest rate the same tokens can be charged at, and why raising the allowance is the cautious
direction rather than the expensive one.

**A turn that ends without saying what it used is charged what was set aside for it.** The work was
asked for and your supplier billed for it, so the reservation stands as the cost. The card and the
daily report both say how many turns that was, because for those turns the figure is the *most* they
could have cost rather than what they did.

**If one turn could cost more than your whole daily limit, the AI cannot start at all**, and the card
says exactly that instead of "waiting until 00:00" — because midnight will not repair it. Raise the
real-money limit on the **Owner** page, or choose a cheaper model; the turn allowance is the security
board's.

**Which model it runs on is yours until the security board is active, and it is on the Owner page.**
Under *What each seat runs on* there is a row of models with what each one costs per million tokens in
and out. One press picks one; *TradeAgent's choice* hands it back to the one this build
ships as the default. It asks once, because it takes no permission and gives none — the daily limit
above is unchanged either way, and a dearer model simply reaches it sooner. It is the single biggest
lever you have over what the AI costs: the dearest model on the list is at least a hundred times the
cheapest. From the first active board seat the choice is the board's, and the card is no longer offered.

Before this existed the model came from a configuration file belonging to the AI assistant, which
you have never opened and TradeAgent never mentions — so the model spending your money was whichever
one that file happened to name. The card's cost line now says which model is running, beside what it
has spent.

**Which models the organisation runs on.** TradeAgent reads the list of models your own AI account offers, after each start and
every six hours, and tries each one before using it: a model joins only if it is given exactly the tools that kind of seat may have.
The Activity page says which ones joined. A position you have chosen no model for runs on the strongest one its unit's daily
allowance can carry at least four turns of; the heads choose for whom they hire, and the "Run on…" buttons on the Organisation page
stay yours. If your account stops offering a model you chose, that position goes on with TradeAgent's own choice and the Activity
page says so. With an API key, which bills real money, only models TradeAgent knows a price for are used.

**Where the money figure comes from.** TradeAgent works the cost out from two things: the token
counts the AI assistant reports at the end of each turn, and a price per million tokens.

The prices it ships with are **the supplier's own published list prices, copied from the supplier's
own page on a stated day** — OpenAI's pricing page, <https://developers.openai.com/api/docs/pricing>,
read on **2026-10-02**, together with the list of models Codex can be set to from
<https://learn.chatgpt.com/docs/models> read the same day. Both AI assistants TradeAgent offers are
billed by OpenAI under the sign-in TradeAgent sets up for them, which is why one page covers both.
Every price carries that page and that date with it, and the Owner page shows you both. The list
includes OpenAI's GPT-6 models — `gpt-6-astra`, `gpt-6.1-sol`, `gpt-6-sol` and `gpt-6-luna` — each at
the price that page gives it, so a turn on one is charged at its own price rather than at the dearest
model's.

Three things follow from that, and it is worth knowing all three:

- **A list price is not your bill.** The same assistant costs per-token on one kind of account and
  nothing per-token on a subscription. What TradeAgent charges against your daily limit is what the
  supplier publishes, which is a ceiling, not an invoice.
- **A price read on a day goes stale on the supplier's schedule, not TradeAgent's.** If the page has
  moved since, the figure on your screen is the old one until TradeAgent ships a new one or you
  correct it yourself. One is already known to be temporary: OpenAI calls `gpt-5.6-sol`'s 4.00 in /
  20.00 out — the model TradeAgent's Codex runs on unless you pick another — a promotional price,
  available at least until 2026-11-21, and publishes no price for after it.
- **When the assistant does not say which model it used, the model TradeAgent asked for is charged.**
  Codex names no model anywhere in what it reports — not even when TradeAgent puts the model on its
  command line, which was measured twice — so this is the ordinary case rather than the odd one. The
  figure is then the list price of the model you picked above, and the card says
  *"priced at &lt;model&gt;, the model TradeAgent asked for — the AI did not say which model it used"*,
  so you can still tell an upper bound from a measurement.
  For an assistant TradeAgent cannot choose a model for at all, the **dearest** model in that
  assistant's list is charged instead and the figure is labelled
  *"estimated at the highest list price — the AI did not say which model it used"*. Charging high is
  deliberate in both cases: it can only stop the AI early, and midnight undoes that, while charging
  low would let the daily limit be walked past.

**If you know what you are actually charged, say so — on the Owner page, under *What a turn is
priced at*.** Two boxes, per million tokens in and per million tokens out. They open on the price
TradeAgent is using, with the model, the page and the date underneath. Your numbers then beat
everything else, for every turn, whether or not the assistant named a model, and the card says
*"priced by you"* instead of calling the figure an estimate.

That press runs **backwards from every other one on that page**, and it says so before it saves. A
*higher* price saves at once: it charges the AI more per turn, so your limit stops it sooner. A
*lower* price asks twice, because it makes each turn count for less against the same limit — the AI
takes more turns and more of your money is spent before anything stops it. A smaller number is the
grant here, and it is the only place in TradeAgent where that is true.

**Zero is not accepted as a price**, and it is the one number that would be worth guarding against:
at zero every turn costs nothing, the day's total never moves, and the daily limit stops existing
while still reading as though it were in force. If your assistant is on a subscription and genuinely
costs you nothing per turn, say that by leaving the price alone and raising the limit, not by
pricing the AI's work at nothing.

**If the card still says the cost is unknown, read that line.** It happens when the assistant reports
no token counts at all, when it names a model nobody publishes a price for, or when a `costs.json`
you wrote cannot be read. The card says which, in those words, rather than showing a comfortable
"0.00 of 5.00" — and while it says so, the daily limit is not holding anything back.

`costs.json`, beside the two files in the next-but-one section, is still there and still wins over
the shipped prices wherever it speaks. **You should not need it.** It exists for an engineer with a
case the two boxes cannot state — a currency other than dollars, a discount for cached tokens, a
model priced per name — and everything on the screen works without it.

Every turn is written down either way, with its tokens, in TradeAgent's own records — so a price
corrected later still tells you what the tokens were.

### The Guidance box

Underneath the button is a box for standing instructions: *"focus on ES during the US session"*,
*"keep positions small until the journal shows three good days"*. Whatever you write there is
included in everything the AI is told, every single time, so you do not have to repeat yourself.

**It steers what the AI works on. It cannot give it permission to do anything.** Writing "you may
trade real money" in that box does nothing at all — the security board's policy (the mode and every
limit, shown on the **Board** page) and the emergency buttons on the **Owner** page are the only things
that decide what the AI is allowed to do, and nothing you type anywhere else can change them.

### STOP AI TRADING does not stop the AI working

**STOP AI TRADING** takes away the AI's permission to **trade**. It does not pause the work, and that is
deliberate: reading the market, testing strategies, and writing up what went wrong are most of the
job, and they are worth doing precisely when nothing may be traded. If you want it to stop
altogether, press **Pause the AI** as well.

### If the AI stops because the disk is running out

While the AI works on its own, TradeAgent watches the free space on the disk it lives on, every two
seconds. **Below a floor it pauses the AI, exactly as if you had pressed Pause the AI**: anything
running ends, its cost is closed, and the work it was doing waits. The floor is a tenth of the disk,
at most 10 GB and never under 2 GB. So a large server keeps its other programs' room, and a small
laptop does not stop long before it has to. **It counts files too**, on a disk that holds a fixed number of
them: a disk can run out of room for new files while it still has space, so when its free file entries
fall below a tenth of all it has (never under 500,000, and never more than a quarter of all) it pauses the
AI the same way. The
Dashboard says what it saw and what to do.

Your positions are still managed and the market recording goes on: neither of them is the AI.
TradeAgent does not start the AI again by itself, however much room comes back. **Free some space,
then press Let the AI work on its own.** The press needs half as much again as the floor (15 GB, on
most computers), so that the AI does not stop again a moment later; below that it starts nothing and
says why. While the guard stands, the Chat page is refused too. If TradeAgent cannot read the free
space for half a minute it pauses the AI the same way, and says that instead: one failed read
changes nothing.

No single file an AI's program writes can pass 1 GB, on macOS and Linux. Windows has no such limit
on a file, so there the free-space check is what stands.

### If TradeAgent will not start the AI because of your own folders (Windows)

The AI tool TradeAgent runs reads two folders on a Windows computer **whatever TradeAgent tells it**:
your account's own skills folder (`.agents\skills` in your user folder) and a folder of settings and
skills for every account on the computer (`OpenAI\Codex` inside `C:\ProgramData`). Anything in
either would reach the AI as its own instructions, settings or tools, so **while either holds
anything, TradeAgent starts no AI at all** and says which folder it is. It never opens what is in it.

If you keep skills of your own there for another AI tool, the Dashboard shows a card naming the
folder and how many items it holds. Press **Move these aside**; the button then says exactly what the
second press will do — "Yes — move 3 items to … (moved aside by TradeAgent); nothing is deleted".
Press it again and TradeAgent renames the folder, whole, to a folder beside it that the AI tool never
reads. Nothing is deleted, copied or opened. The card then says what moved and where, and how to put
it back: rename that folder to its old name again, in File Explorer. The AI will not start while it
is back.

If Windows does not let TradeAgent rename the computer-wide folder — another account or an installer
put it there — the card says so, and an administrator of the computer can move it.

*Not walked on a Windows 11 laptop yet: the rule and the card are proven on the Windows Server that
TradeAgent's checks run on, which has no such folders of its own.*

### Your chief and the organisation

TradeAgent's AI is an organisation, and at its head sits **the chief**. Under it the chief can set up
units and hire positions into them — the organisation grows only as far as current work needs. All of it
is on the **Organisation** page: the chart, and the chief's own card.

**Appointing and activating the chief.** On the chief's card, first choose the seat the chief runs on —
each button names an AI program and a model — then press **Appoint a chief**. Its second press appoints
one, *dormant*: it does nothing until you press **Activate**, again two presses. A chief on a real model
is activated only once TradeAgent has proven, on this computer, that the AI's sealed workspace holds;
until then the press says so and nothing changes. **Replace the chief** ends the chief, cancels its open
mandates and appoints a new one on the seat you chose; **Remove the chief** ends it and cancels its open
mandates, and nobody takes its place. Both are two presses. All four are yours until the security board
is active; from then the board appoints and replaces the chief by an act two of its seats make, and you
can still remove it.

**Once a chief is active, the Chat page is the chief's.** What you type is recorded for the chief, and
the chat says so under your words: the chief reads them at the start of its next turn, and its answer
shows on the same page. Your words reach it as information; your own controls stay yours, in the app.
**Stop** on the Chat page still stops a turn of the chief's that is running. The Operations Director
and the Research Director, described below, stay asleep while a chief is active.

**What the chief may do on its own.** It may charter a unit under its own and hire positions into the
units under it. Each of those is written down with the reasons and at least one forecast, inside the
organisation's bounds — among them, no more than two units chartered, closed or merged in seven days,
and never a seventh division — or it is refused in words and nothing is written. A position it hires
activates itself only where TradeAgent admits it: once TradeAgent has proven the AI's sealed workspace
on this computer, and with room for one of its turns inside the budgets in force. Otherwise it stays
dormant and waits under **Positions waiting to be activated** on the **For you** page. TradeAgent asks
the same question again as it goes, and the position starts by itself once the answer is yes; you can
activate it there before that, or veto the hire. A unit chartered
or closed, or a position hired or retired, by the organisation can be vetoed under **Changes to the
chart you can veto** on that page, for as long as the chart still lets it be undone; a veto puts the
chart back. The chief places no order: only the Operations
Director can send one, and what trades on paper is a tested, frozen strategy, never an AI's answer.

**When the chief wakes.** It takes a turn only while the AI works on its own (see above). Then it wakes
when it asks to be woken, when work is addressed to it, every 4 hours while no work is moving and it has
not asked, and otherwise at its ceiling — 24 hours after its last turn. Those figures are the security
board's, shown on the **Board** page as *The longest a head waits between looks* and *The shortest wait
before a seat is woken again*; the app's founding values stand until the board decides. The 4 hours never
goes below what this version ships with, whatever the board sets.

**Wake the chief once.** Beside an active chief, this press gives it one turn now, on your plan, so you
can watch its first turn instead of waiting for its ceiling. The first press shows the whole sentence of
what the second will do, including what wakes the chief after it; nothing else is started. One press is
one wake: until that turn has run, it raises no other. It is refused, in words, while the AI is not
started or is paused. **To stop the chief**: **Pause the AI** on the Dashboard, or **Remove the chief**
on its card, which gives the Operations Director — and your chat — back.

**The AI's helpers and the internet, on Windows.** The positions the chief hires work in sealed
workspaces, and on Windows those start with no internet. **Let the AI's helpers reach secure websites**,
on the Organisation page, lets them reach secure websites (port 443) and nothing else: one press, then
Windows asks once whether to allow the change — click Yes — and TradeAgent checks it in each of the AI's
eight sealed workspaces on this computer before it says so. If you click No, they keep working with no
internet, and you can press again whenever you like. One thing to expect once it is on: a program inside
a sealed workspace that checks whether a website's certificate has been withdrawn can fail that check,
because the check is made over a port the rule keeps closed. TradeAgent's own market data and downloads,
and your AI sign-in, happen outside those workspaces, so this does not touch them.

### Before there is a chief: the AI is two roles, one at a time

Until you appoint and activate a chief — and again after you remove one — what you talk to on the
**Chat** page is the **Operations Director**. It chairs: your words reach it
first, before anything else it is told, and it decides what happens with what the other one finds.

Beside it is a **Research Director** — hypotheses, data, backtests. It never talks to you and it
never places an order on your behalf; it writes what it found and hands it up. TradeAgent runs the
two of them **one at a time**, never together, and carries work between them: the Research Director
writes a short report, TradeAgent puts it in the Operations Director's folder and wakes it to read
it; the Operations Director writes a short agenda back down the same way. Neither can write into the
other's folder, and neither can create work for itself.

Both are the same AI tool with the same permissions. **A role is not a rank**: nothing about being
the chair lets it trade more, raise a limit or change a setting — those are the security board's policy
and your own **Owner** page, and nothing else.

Two things about them are yours until the security board is active, on the **Owner** page under *What
each seat runs on*, and a third is the board's:

- **What the Research Director runs on.** Two choices, and they are two different kinds of thing.
  *The AI tool on this computer* is the program TradeAgent installed for you, started with no window,
  once per turn. *TradeAgent's own worker* is TradeAgent talking to the AI provider itself — see below.
- **The model the Research Director runs on.** A cheaper model here buys the research more turns for
  the same money. Leave it on *TradeAgent's choice* and it runs on whatever the row above says.
- **The split of the daily limit** — the security board's, shown on the **Board** page, 50/50 as the
  app's founding value. It divides the limit above between the two roles; it never adds to it. A role that has spent its share stops taking turns and the other one
  carries on, which is the point — without a split, whichever role woke first would spend the whole
  day.

### TradeAgent's own worker

The AI tool on your computer is somebody else's program. TradeAgent can start it, stop it and read
what it prints, and that is all: it decides for itself what to read, how much of it to read and what
to do next, so the limit on how much one turn may use is a number TradeAgent can only check
*between* turns. A turn that reads far more than you allowed has already been billed by the time
TradeAgent sees it.

**TradeAgent's own worker** is the other way round. TradeAgent calls the AI provider directly, so
every single request is one it composed itself — and that changes three things:

- **The limit bites inside a turn.** Before each request TradeAgent adds up what that turn has used
  so far and stops if the next request would pass what you allowed. The turn ends with its work kept,
  and the Chat page says which limit stopped it.
- **It has a fixed set of tools and cannot ask for more.** It can read files in its own folder,
  write into its own `out` and `trading` folders, read the trading surface, read the market data
  TradeAgent holds, read your daily report, and ask TradeAgent to **backtest a program in its own
  folder** — TradeAgent runs the program over its own market data and works out every figure itself,
  so a result is something it was measured on rather than something it says about itself. That places
  no order and proves no fill. It can also **ask TradeAgent to judge a program it has already
  backtested** over the months you held back — it gets a verdict and a reason in words and never a
  figure from those months, and the campaign's small budget of judgements is what stops it asking over
  and over; a judgement you interrupt, with Pause or by closing TradeAgent, records nothing and is
  taken when it asks again, at no second cost unless you renew its campaign first. There is no shell,
  no way to install anything, and no way to reach the internet. Anything else it asks for is refused
  and written down.
- **Everything it asked for is recorded.** Every read, every write and every trading call it made —
  served or refused — is in TradeAgent's own records, which it cannot edit. That is not true of the
  AI tool on your computer: what that program reads, nothing outside it can see.

It can do **less** than the AI tool, not more. It still cannot place an order unless its role is
allowed to, and the Research Director never is.

**It needs a key, and TradeAgent will not save it.** Paste your provider's API key into the box
under *Key for TradeAgent's own worker* on the **Owner** page. TradeAgent keeps it in memory while it is open, sends it with each
request, and forgets it when you close the app — so you paste it again next time you start. That is
deliberate and it is the honest reason: nothing on Windows yet stops the AI's own program from
reading the files TradeAgent keeps, so a key written into one of those files is a key the AI could
read. Until that is fixed, the key does not go in a file. Your daily report says **harness key: held**
or **not held** so you can tell at a glance, and it never contains any part of the key itself.

**Your key goes to one address, and the box tells you which before you paste.** Under the box TradeAgent
shows the one address the key will be sent to — normally TradeAgent's own built-in address for your
provider — and it keeps the key for that address and no other. If the address is anything else, the line
turns orange and says *not TradeAgent's built-in address*, shows the built-in one beside it, and **Use this
key** asks a second time, naming the address. Something on your computer changed it, and the AI's own
program is one of the things that could; if it was not you, do not paste your key. TradeAgent never
remembers that second press: after a restart it asks again. And if TradeAgent's own worker is ever about to
send your key to any address other than the one you pasted it for, it does not send anything: it forgets the
key, charges that turn nothing, and the Owner page then says no key is held. Paste it again if the new
address is the one you meant.

With no key held, a role set to TradeAgent's own worker **sends nothing at all** and the Owner page
says so in orange. Any turn it is woken for in the meantime ends at once and is charged nothing — not the
amount set aside for it. Nothing is lost; it starts working the moment you paste one.

Their folders sit side by side: **Open the AI's folder** on the Dashboard gives you the Operations
Director's, and `research` beside it is the other one's. Each has an `in` folder — what TradeAgent
delivered to it — and an `out` folder, which is the only way anything leaves.

### Perception — Jev's key, its budget and a test question

TradeAgent can ask a *decision model* — Jev, at TypeSafe or through OpenRouter — short typed questions,
each answered with probabilities. Nothing asks it anything yet except the test on its card, and no AI
can reach any of it. Everything about it is on the **Owner** page, in the **Perception** card under
*Real money*:

- **Which decision model.** Two buttons, one press each. The one you choose is the one whose price and
  limits the card shows and the one a key you paste is kept for.
- **The key.** Paste it into the box and press **Use this key**. Like your worker's key it is kept in
  memory only, for one address, and never written to disk — paste it again after a restart. The card
  shows the address it is kept for, never the key; **Forget the key** takes one press.
- **The budget.** The most perception may spend in a day, inside your daily AI limit and never on top
  of it. Raising it asks a second time and names the figure; lowering it, or 0, saves at once. Beside
  it the card says what perception has spent today, and says so when your daily limit is the one that
  will stop it first.
- **What it costs and how fast it may be asked**, each with the day and the page it was read from.
  Where the host documents no rate — OpenRouter does not, for this model — TradeAgent applies its own
  bound: one question in flight at a time and one a second. If the host answers "too many requests",
  "overloaded" or "payment required", TradeAgent asks it nothing more until the time it named, or for a
  short wait of its own that grows with each such answer. A question it holds back costs nothing and
  the card says why, and until when; TradeAgent never retries or waits on its own.
- **The terms**, in two sentences with both agreements' addresses. Through OpenRouter, which agreement
  covers Jev's answers is not known, and the card says so.
- **Ask a test question.** One press asks the model your key is kept for one fixed, neutral question —
  nothing of yours and no market data — and the most it can cost, one question's worth at that model's
  price, is written beside it; when your key is kept for the other model than the one the card shows,
  the line says so and names the one it will ask. The card then shows what happened: who answered and whether it was the exact model
  TradeAgent asked for, the probability it gave, how long it took, and what it cost — the host's own
  bill when it reports one, otherwise TradeAgent's estimate at the list price, and it says which. A
  question that failed keeps the most it could have cost as its cost, because nobody said what it used.

The first test question you ask is the first request TradeAgent has ever sent to either host.

**Lenses — the questions the AI would like asked.** A *lens* is a fixed set of these questions about one kind of item
the market-context tape records — an OKX announcement or a GDELT news item — together with which parts of the item
the questions may see. TradeAgent ships one (about announcements: what kind of event, what it means for holders, how
soon it matters, and whether its text is trying to instruct a machine), and the AI may propose more. TradeAgent checks
each proposal, gives it a version number and a fingerprint of its own, and keeps it for good; a proposal that names a
model, a key, a budget or anything that is not the tape's own text is refused. **Proposing a lens asks nothing and
spends nothing**: no lens is asked of any model yet, and when they are it will be inside the perception budget you
set here. Why the AI thinks a lens is worth asking is its own claim, kept in its research ledger and not in the lens.

### Where its memory lives

Every so often the AI starts a fresh session and remembers nothing of the previous one. It keeps two
files in its own folder so that this costs nothing — a plan, and a journal of what it tried, what
happened, and what the money did. You can read both: **Open the AI's folder** on the Dashboard, then
`trading`. They are ordinary text files, written for a person.

TradeAgent keeps a copy of both at the end of every turn, so what the AI planned last week is still
readable after it has rewritten the file — and it holds each one to a size, because the AI reads them
in full every turn and pays for every line: if a plan or a journal grows past that size TradeAgent
refuses the new version, keeps it in the folder's `trading/archive` so nothing the AI wrote is lost,
puts the last one it accepted back, and tells the AI so on its next turn.

## The four modes

**The mode is the security board's decision, not a button in the app.** The **Board** page shows the one
in force, who decided it and since when. Until a board seat is active it is the app's founding value,
**Practice**, with real money switched off — and nothing in the app selects a real-money mode.

| Mode | Meaning |
|---|---|
| **Watch only** | The AI can look at everything and place nothing. |
| **Practice** | Orders go to a simulated account. Nothing real. |
| **Real, ask me first** | The AI proposes each order; nothing is sent on its own word. |
| **Real, fully automatic** | The AI trades on its own, inside the limits in force. |

The two real modes are named for a later decision of the board. In this version no policy can select
either — the board's acts refuse one, and TradeAgent refuses to read one — so neither is ever in force.

What stays yours keeps the rule that runs through all of TradeAgent: giving the AI room asks twice,
taking it away happens at once, because a screen that argues with someone trying to stop is a screen
that gets people hurt.

**A home an earlier version armed for real money is refused, in the app.** If your settings were saved by
an earlier version with a real-money mode or real money switched on, this version sends nothing to your
broker and says so — naming both versions — in a notice at the top of the window, whatever page you are on, with one
button: **Set aside the earlier real-money setting**. One press, because it only takes away. Your old
settings are kept exactly as they were under their own name, nothing is converted or deleted, and the
founding policy (Practice, no real money) governs from then on.

### While real money is switched on, TradeAgent will not start the AI at all

In this version real money cannot be switched on at all, so you will not meet this refusal; it is kept
for when the board's real-money decision is built.

**This is deliberate.** Nothing on a Windows PC confines the program of the Operations Director and the
Research Director (the positions a chief hires work in sealed workspaces instead):
it is a separate program TradeAgent starts, it runs as you, and it can read and write whatever you
can — including TradeAgent's own files. TradeAgent does hold it in a job that dies with the app, does
hand it a short list of environment variables rather than a copy of its own, and does check which
program is on the other end of the AI's connection before believing anything it says about itself. But
none of that is a sandbox, and the Checks page says so in those words: **OS sandbox: NONE**.

So in the one configuration where that gap would matter — a real-money mode **and** real money switched
on in the policy in force — TradeAgent refuses to start the assistant and says:

> Real-money trading is switched on, and no operating-system sandbox confines the AI assistant's
> program on this computer: it runs as the same Windows user as TradeAgent and can read and write
> whatever that user can. TradeAgent will not start the AI assistant in that configuration. Switch
> real-money trading off, or choose Practice or Watch only, and the AI runs exactly as before.

**Watch only, Practice and both real modes with real money OFF are completely unaffected**, and so is
everything else the AI does. Choosing a real mode is not what triggers this — arming it is. When a real
sandbox exists, this refusal lifts on its own and nothing else changes.

### There is no per-order approval any more

Earlier versions raised an amber bar — *"The AI is asking permission"* — and showed an **Approve** and a
**Decline** button on the Dashboard for each order the AI proposed in *Real, ask me first*. Both are gone:
whether real money is used is the security board's decision, and a press per real order cannot be one of
its decisions. In this version no real-money mode can be in force at all, so nothing is waiting for
anyone to approve it.

## The three emergency buttons

They are separate on purpose.

| Button | Presses | What it does | What it does *not* do |
|---|---|---|---|
| **STOP AI TRADING** | one | Takes away the AI's permission to trade, instantly | Does not touch your existing orders or positions |
| **RESUME AI TRADING** | two | Gives that permission back | Does not place anything by itself |
| **Cancel all working orders** | two | Cancels the orders it found, one by one | Does not close positions you already hold |
| **Close all positions** | two | Sells/buys to flatten everything, at market | — |

**STOP AI TRADING** is one press, and it is at the top right of the window whatever you are looking at
— small, with a red light beside it, not a large red button: it does not need to shout to work. It is the one
control you never have to go looking for. It is instant, it is safe, and it changes nothing about
your money — it only takes the AI's permission away. It is one press because a mis-press in that
direction costs nothing and hesitating costs money.

**Going back is two.** When the AI is stopped the same button says **RESUME AI TRADING**, and
pressing it turns it red and says *"Confirm: let the AI trade again"*; only the second press does
it. That direction is not free — in a real-money mode it hands the permission back to something that
places orders — so it is the same two presses as everything else here that gives rather than takes.

The other two move money, so they are two presses: the first press changes the button into the
sentence it is about to carry out — *"Confirm: close all positions with market orders"* — and only
the second does it.

### What the other two do afterwards, and why it looks like an alarm

**Both of them stop the AI from trading until you have read the result.** That is deliberate, and it
is the most surprising thing on this page, so it is worth understanding once.

Before either one touches your broker, TradeAgent writes down every order or position it is about to
act on — one line each. Then it sends the instructions. From that moment those lines count as work
whose outcome is unconfirmed, so trading pauses and each line appears on the Dashboard for you to
confirm. Each line says what TradeAgent asked for, what the platform answered, and — read fresh from
your account a moment later — what your position on that instrument is *now*. Those are two different
facts, and a close that reported "filled" over a position that is still open is exactly the case this
exists to show you.

You clear each line the same way you clear any unconfirmed order: type what you saw into the box —
it says *"What you saw in ATAS — required"*, and the buttons stay switched off until you have — then
press the button that matches. Editing what you typed switches the buttons off again, because the
words are the assertion. Trading resumes when the last line is cleared. A close the platform took and
has not finished offers three answers: **Our record is right — it is working**, **It is no longer
working at your platform** (it was cancelled there, even if part of it filled first) and **It was
filled**.

**A second press while lines are still open is refused**, with the time of the first one: *"close-all
sent at 14:32; resolve it first."* There is no retry button, and there is no press that a failure can
leave stuck forever — the record is the press, and a person ends it.

**Close all positions re-reads your position immediately before it sends anything.** If it has moved
since you pressed, it stops and asks you again rather than closing a number that is no longer true.

**And if an earlier order on that instrument was never confirmed, it deals with that order first** —
it asks ATAS what became of it and cancels it if it is still sitting there, because an unconfirmed
order that fills after the press would undo the flattening and leave you the other way round. When it
cannot get an answer about that order it closes every other position and leaves that one alone, and
the line it writes says so by name: *"nothing was sent for ES … your ES position may still be open."*
Open ATAS, look at that instrument, clear the line with what you saw, and press again.

**And if an earlier order to close that position is still on its way, it asks ATAS about that one
first too.** A market order TradeAgent sent that ATAS has taken but not yet filled has not moved your
position, so a second close sized beside it would fill with it and leave you the other way round. So
before each instrument's close, Close all asks ATAS what became of every such order, and what ATAS
says decides that instrument:

- **It has finished and nothing filled** — the close goes out, as always.
- **ATAS still has it working** — Close all cancels it there, asks again, and closes once ATAS says it
  is gone. If it will not cancel, nothing is sent for that instrument, on this press or any other,
  until that order has filled or been cancelled in ATAS; then clear the line and press again.
- **It filled** — nothing is sent for that instrument this time: your position has changed, and ATAS's
  own position may not show the fill yet. Press again; the next press closes what is left.
- **It belongs to another press** — the loss budget's close, say, or your own earlier Close all — nothing
  is sent beside it. Answer it on the Dashboard once it has filled or you have cancelled it in ATAS —
  **It was filled**, or **It is no longer working at your platform** — then press again. If you had
  already answered it as still working, Close all puts it back on the Dashboard for that answer. Where
  your platform can show its order history and still lists that order working, your answer is turned
  down and nothing is recorded, because an order still working there can still fill. Where that history
  shows the order already finished the other way — filled when you answered it is no longer working, or
  cancelled when you answered it was filled — your answer is turned down too and nothing is recorded:
  the message names what your platform shows and the answer that matches it. Close all never closes
  beside another press's order.
- **ATAS cannot say what became of it** — that instrument is left alone and its line says so by name,
  with what a second press would do: *"Answer this press on the Dashboard and press Close all again, and
  it closes ES over that order: should it still be working and fill, ES ends the other way by up to 2."*
  That is the one case where a press sends a close beside an order nobody can account for, and it only
  ever happens on your second press, after the first has told you so in words. So before you press
  again, look for that order in ATAS: if it is still working there, cancel it there first, and the second
  press then closes your position alone.

Every other instrument is closed as usual; one instrument waiting never holds up the rest.

**None of this survives in the app's memory.** Close TradeAgent in the middle of an emergency and
reopen it: the lines are still there, and trading is still paused. That is the point of writing them
down first.

### When an emergency cannot get an answer

An emergency press waits **two seconds** for ATAS, and no longer. Two seconds is not generous and is
not meant to be: someone pressing this button is trying to stop, and a button that sits there for
thirty seconds is a button that has failed them.

**The two seconds are ATAS's, and only ATAS's.** Before and while it sends, TradeAgent writes down
what it is about to do — that record is what keeps trading paused until you have seen the outcome —
and the time those writes take on your computer is not taken out of the two seconds. On a slow or
busy disk the press can therefore take a little longer to finish, but it never gives up on ATAS
early because TradeAgent's own writing was slow. It used to: on a test machine that had slowed
down, "Cancel all working orders" ran out of its two seconds writing down what it was about to do,
before it had asked ATAS anything, and cancelled nothing.

If the two seconds run out, you get this, and it is worth reading slowly:

> **'cancel-all' is NOT confirmed — check your positions and orders in ATAS.** The bridge is …; ….

(The word in quotes is whichever instruction it was: `cancel-all`, `close`, `cancel`, `place`.)

**What it is telling you.** TradeAgent asked ATAS to close everything and did not hear back in time.
It does **not** mean nothing was sent. It does not mean everything was sent. It means nobody knows
yet, and the only place the truth exists right now is ATAS itself.

**What it is asking you to do.** Open ATAS and look — at your positions, and at your working orders.
Whatever is on that screen is what is true. Then come back to the Dashboard and clear the lines with
what you saw. Do not press the emergency button again first; it will refuse, and it is right to.

If instead you see *"could not be read, so the operation was not started. Nothing was placed or
cancelled"*, that is the other kind: TradeAgent could not even read what it needed before starting,
and nothing went anywhere. Different sentence, different meaning, on purpose.

## The seven safety limits

**They are the security board's, shown on the Board page** — each with its value, the version that set
it and who decided it. Until a board seat is active every one of them is the app's founding value; no
button in the app changes one, and the AI cannot raise them and has no command to ask. They are enforced
before anything reaches your broker, and a new value applies to the next order. Note the three where
"wider" is not "larger": **0** for the money limit and for the two loss limits means *not enforced*, the
widest that limit gets.

The seven:

- the most it can buy or sell in **one order**;
- the most **money** one order may be worth (off by default — see below);
- how many **positions** it may hold at once;
- how many **orders per minute**;
- the most it may **lose on one position**;
- the most it may **lose in one day**;
- **which instruments** it may touch at all.

**The two loss limits are the only ones about what has happened rather than about what is being
sent**, and they are in your account's currency: once the day is down by the amount in force — money
already lost plus what your open positions are down right now — the AI is refused every order that
could take on more, and once one position is down by the per-position amount it
may not be added to. **Closing or reducing a position is never refused by them.** Both start at **0**,
which means not enforced — but no real-money mode can be in force until a daily one is set, and the
refusal says so, because nobody is watching the day for you.

**TradeAgent watches the day itself, and a breach is written down.** It re-measures your open
positions every few seconds — not only when the AI sends something — so a position that goes through
your daily limit while the AI is quiet is still caught. When two separate readings a few seconds
apart agree that a limit is breached, TradeAgent records it: the Owner page then says so beside the
emergency buttons, the daily report says since when, and the AI is told the same thing in its own words. One
odd price does not close a day; two readings that agree do.

**Once it is closed it stays closed for at least 24 hours**, and that is deliberate. It does not
reopen because the AI closed the losing position at a smaller loss, because TradeAgent was restarted,
or because you raised the limit afterwards — those are all the same event, and a limit that unwound
itself the moment the number moved would not be a limit. There is no command the AI can send that
reopens anything.

**The 24 hours and the window below it are the security board's.** The **Board** page shows both —
*How long it stays closed after a losing day* and the days in which a second losing day holds it — at 24
and 7, the app's founding values. On these two the SMALLER number is the one that gives the AI more room:
a shorter pause is more days it can lose a budget in. Neither change touches a closure that is already
standing: every closure is judged by the numbers that were in force when it happened, and the Owner page
and the daily report both say which those were. A number in force today applies to the next one.

**Twice in a week and TradeAgent will not reopen it at all — a person does.** One bad day is what the
limit is for, and TradeAgent handles it. A scope that reaches the limit a SECOND time inside that window
is a strategy or a market to look at, and letting code hand it another budget every day is not what a
limit is for. So it is held: on a paper scope the Owner page shows a *Held for you to look at* card
naming both days, and the AI is told the same thing and told that nothing it can do changes it.

On a paper scope the card is how you release it — yours until the security board is active, then the
board's, and the card says so. A scope held outside paper trading is never yours to release: the card is
not offered for it, and while one is held on the account the release is refused in words and nothing is
released, because a release lifts every hold on the account at once. You type what you looked at — that box is required, because it is the
only record of why you decided it could trade again — and press twice. **Releasing lifts that hold
and nothing else:** the closure still has to run its time, and TradeAgent still has to see your book
flat, before anything trades. Your note is kept and is quoted back on the Owner page and in the
daily report. The AI has no command that asks for this, and nothing it puts in a document reaches it.

**TradeAgent reopens it itself, and only once it has looked.** It used to lift at the next UTC
midnight, which meant a limit reached at 23:58 was two minutes of pause on an account that had just
been closed out. It now lasts a full day from the moment the breach was confirmed, and even then it
lifts only when TradeAgent can see that a fresh reading of your platform shows nothing open on it,
that everything it sent when it closed your book is accounted for, and that this computer's clock has
not been moved backwards. The Owner page and the daily report both say the earliest it can lift, and
if something is in the way they say what — those are the cases where you have to look, because
waiting will not clear them. When it does lift, TradeAgent writes that down too, with what it checked.
Section 4 of the daily report lists every closure inside the window with the rule it was judged by
and how it ended, so a run of them is visible as a run rather than as one line about today.

**And TradeAgent closes your open positions.** A budget about what has already been lost that left
the losing position open would go on losing, so the moment a breach is confirmed TradeAgent cancels
every working order that could add risk, waits until your platform confirms those orders are no
longer working, and then closes what is open. It may only send orders that REDUCE a position, and it
checks that against a fresh reading of the position immediately before each order — a close that
would reverse or open anything is refused and nothing is sent for it. The AI cannot start this, stop
it, or ask for it; there is no button for it either.

**It tells you one of two things, and the second one needs you.** The Owner page, the daily report
and the AI's own status all carry it. **Closed and flat** means the closes were filled and a fresh
read of your account says nothing is open. **Could not be confirmed** means something did not
answer — a close your platform refused, an order that would not cancel, a position still showing —
and then TradeAgent stops all AI trading and leaves the records on the Dashboard for you, exactly as
it does after you press Close all positions. **Go and look at your platform when you see that.** It
is the one case where the software is telling you it does not know where your money is.

**One of those it can answer for itself.** When a close went out and its answer was lost on the way
back, TradeAgent asks your platform's own order history about it a few seconds later, where your
platform can show that history. If the history says the close is finished, TradeAgent writes that
down and clears its own records: the account reads flat, or — if something is still open — it closes
what is still there once more, with the same checks as the first time. If the close is still
working, nothing is decided and the records stay on the Dashboard for you. If the history cannot find
the close at all, that settles it only on TradeAgent's paper account and the practice simulator, where
every close carries TradeAgent's reference and the history is complete: once the close can no longer
be on its way there, TradeAgent records that it never reached your platform and closes what is still
open once more. On ATAS a close carries TradeAgent's reference only once it has been identified, so a
lost close there that cannot be found proves nothing, and it is yours to confirm, as before.

**And once you have answered it, your answer counts.** When you confirm a lost close on the Dashboard —
"It was filled" or "No order exists" — TradeAgent takes your answer as what became of it, once the close
can no longer be on its way to your platform. Then, exactly as when the platform answers: the account
reads flat and nothing more is sent, or TradeAgent closes what is still open once more, with the same
checks — cancelling any order still working on that instrument first, so a close you thought was gone
cannot fill on top of the new one. Where your platform can show its order history and still has that
close working, the platform outranks your answer: nothing is decided until the platform finishes it. And
once you have answered every record TradeAgent left, it stops asking you to confirm them; the Owner
page, the daily report and the AI's status say what it is still waiting on instead.

**Every close it sends is answered this way, the second one too.** If the answer to the close it sends
once more is lost as well, TradeAgent asks your platform's history about that one the same way — or takes
your answer to it — and then it is done: the account reads flat, or what is still open is yours to close
at your platform, and TradeAgent says so. It never closes a third time. Once your platform reads flat and
the closure has run its time, the account reopens as usual. The same goes for a position TradeAgent closes
because it could not work out what it was worth for longer than the policy in force allows (*Close a
position nobody can value after*, on the Board page): if the answer to
that close is lost, it asks your platform's history (or takes your answer), clears its records so trading
and its other such closes are not held up, and — only if the position is still open and still cannot be
valued — closes it once more. If a price for it has come back, it leaves it open and says why: your loss
budget can measure it again.

**And one more, which is not an answer yet: "has NOT closed your open positions yet".** That is
TradeAgent saying it could send nothing at all to your platform — your account or your positions
could not be read in time — so nothing was sent and there is nothing for you to confirm. It tries
again on every pass, every few seconds, until the positions are closed, and the account stays closed
to new risk meanwhile; the closure does not lift while anything is open. If the message stays, look
at your platform and its connection.

The defaults are deliberately small. Start there.

*Note on order value:* for futures this limit is off by default, because a single contract is worth a
very large amount on paper while needing much less to actually trade. A value limit set carelessly
would block every ordinary order. The number of contracts is the limit that means something for
futures.

*Note on instruments:* an empty allowlist allows **nothing**, not everything. Until the policy in force
names at least one instrument, every order is refused. That is on purpose: "nobody has said which ones
yet" and "any of them" are different sentences, and only one of them is a decision. The founding policy
names BTCUSDT, and on TradeAgent's own paper venue and the practice simulator it allows every instrument
they list.

## Letting TradeAgent run its own paper experiments

**The paper envelope is the security board's grant**, shown on the **Board** page. Until a board seat is
active it is the app's founding envelopes: one for each pair under evidence (BTC, ETH, SOL, BNB and XRP against
USDT) on TradeAgent's own paper venue, each worth at most 5,000 USDT in all across up to three runs, and no end date
until the first active board sets its life. Each run's orders are bound by its own share of its pair's envelope, not by the
one-order limit in the list above; that limit still binds every other order, and any figure the board sets for it binds what a run opens
but never what it closes. The orders-per-minute limit works the same way: paper runs that signal together may send 45 a minute between them, so
that each entry gets its stop and target, and every other order still sees 6; any figure the board sets binds the runs too. If a stop or target is
refused anyway, the run asks again by itself, and until one rests its line on your pages says **UNPROTECTED**.
A version only ever goes into the envelope of the pair it trades. It is the one thing TradeAgent is
handed without any money. Under it, whenever TradeAgent's own referee finds a version favourable
on months it was never shown, TradeAgent puts that version into the grant by itself and tells its
research role, without asking you again: that is the whole point of the card, because a strategy
cannot earn the forward evidence that promotes it until something runs it forward. When more than one is waiting, the one
with the stronger research record goes first, and one whose held-back months the AI that wrote it may already have read
about (the report says "may be remembered") goes after every one whose months it cannot have. A version the referee could not judge
either way — it traded nothing on the held-back months, or lost over less than a year of them — may also go in, but only
inside a grant of three or more runs at a time (each founding envelope carries three, so one per pair): at most a third of the runs, one per
line of research at a time, once, for 90 days, each charged one of its campaign's research trials, and its verdict stays
refused. What it cannot do
is anything else. The account must be a practice account on **both** your platform's word and the
account's own, and TradeAgent must be in *Practice* — stricter than it is for a single order, because
this grant is spent while you are not watching. Nothing written under it is capital,
and it can never authorise an order in *Real, ask me first* or *Real, fully automatic*, on another
platform, or on another account: those are separate refusals, not a setting. While a grant stands,
that account also stops accepting AI orders that do not say which strategy version they are for —
your own orders on it are untouched. Taking it back is always yours: **Withdraw this paper envelope**, on
the **Owner** page under *What TradeAgent is running*, takes it back in one press plus a confirm, and
everything running under it stops at once. A grant with an end date ends on it, and nothing renews it.

*Running now*, beside it on the Owner page, is what is actually being run, which is a different fact from what is
allowed: a grant is a ceiling, and a deployment is TradeAgent running one frozen version forward on
your practice account under it. Each line says the version, the instrument, the account, whether the
run is **active**, **suspended** or **ended**, and the last minute every one of its orders was
settled on. A run is *suspended* — sending nothing at all — whenever the platform, the mode or the
account TradeAgent is operating is not the one the run was started on; it is never quietly pointed at
the new one. If a line says an operation is **unresolved**, TradeAgent sent an order and cannot yet
say what happened to it: it will not send that order again, and it will not start a replacement run
until you or the platform settle it on the Dashboard. Each run's line also says what that run
itself holds, at what average price, and what it has made or lost after the costs your platform
reported — its own trades, never a position of yours on the same account. **Stop paper deployment**
ends the run in one press plus a confirm — it cancels whatever that run has working, closes what that
run bought and nothing else, and records why. If something else already closed it — you pressed
**Close all positions**, say — the run's line says its end found it closed outside the run, and
nothing more is sent. A stop ends the run and that version's place on paper on this account, whoever
stopped it, you or the organisation: no fresh run of it starts, and it does not come back, not even
under a new grant. The line says who stopped it and when. Its slot in the envelope frees once the
ended run is fully accounted for, so another version can take it, and the grant itself stands. A run
that ends by itself is different: its place on paper stands and TradeAgent may start a fresh run of
it once the ended one is fully accounted for. If the close
could not go out when the run ended — TradeAgent was installing an update, AI trading was stopped,
the platform was not answering — the line says the run is ended and **NOT closed**, and why. Nothing
was sent, so TradeAgent sends that close again by itself, at most once a minute, as soon as nothing
refuses it, and starts no fresh run on that account and instrument until the position is closed.

## If TradeAgent says your settings could not be read

Everything you had set is stored together, and a version change or an interrupted write can leave
that record in a state this version cannot make sense of. When that happens TradeAgent does **not**
carry on with whatever it can salvage, and it does not fall back on the settings a new install ships
with. It stops the AI and allows nothing, and the Dashboard says *"your settings could not be read;
trading is stopped until you review them on the Owner page."*

To fix it, open **Owner**. A yellow panel at the top says the same thing. Check every value on that
page — your real-money limit, the price of a turn, what a paper fill pays — and press **Save the daily
limit** to save them again. The panel disappears as soon as you do. Your account goes the same way, so
choose it again under *Connections* on the same page. The mode and the limits are not in your settings
at all — they are the security board's policy, on the Board page — so there is nothing of theirs to put
back. Nothing here needs a file, a folder or a command: if you can see the panel, you can undo it.

## If a backtest says it will not guess an instrument's size step

Some venues let you buy a hundredth of something and some only whole contracts. That step matters:
a size is always rounded **down** to it, so the wrong step makes every number a test produces a
number about a position nobody could have taken.

TradeAgent keeps a list of the venues and instruments it knows of, and each entry says who says so
and whether anyone has actually **checked** it. The AI can read that list; it cannot write it. The four
practice-simulator contracts are marked checked, because the simulator is TradeAgent's own and there is
nobody else to disagree with. The Binance pairs are checked by **TradeAgent itself** — the one you chose
under **Market data** and every pair whose history it holds for judging strategies, one after another: it asks Binance for its own published definition of each pair — the price step, the size step and
the smallest order — at Binance's own address, when it starts and every six hours while it runs, and for the
chosen pair also when you change it under **Market data** on the Settings page and when you press **Check
now** there. A successful check is used
for seven days. The line **Instrument check** on that card says *verified against Binance spot's
published instrument definition on …* with the numbers, or *not verified:* and why — no answer, an
answer TradeAgent could not read, a check more than seven days old, or an address that is not Binance's
own, which TradeAgent refuses to ask at all.

So when the AI asks for a backtest and does not name a step itself, and the pair is not verified, it
refuses and says so instead of picking a number. The refusal names the two ways forward, and neither
needs a command prompt:

- the AI can state the step itself, and the record of that run then says the number was the AI's; or
- you can choose that pair under **Market data**, or press **Check now** there, and TradeAgent reads the
  numbers from Binance itself. Nothing needs a file.

A check confirms what Binance published at that moment. It does not promise that every order sized to
it would be accepted, and it does not make a size clear Binance's minimum order value (5 USDT for
BTCUSDT when this was written), which TradeAgent records beside the check and does not yet apply.

Nobody has to write a `venues.json` any more. If one exists in TradeAgent's own folder and cannot be
read, it behaves like the files in the next section: nothing is served from it, the shipped entries
do **not** quietly stand in for it, and every backtest that does not name its own step is refused
until the file is corrected or deleted.

TradeAgent does **not** keep venue fees in that list, and the minimum order value it reads from Binance
is shown and not applied; a fee taken from a table nobody checked would look like a measurement and would
not be one. What it does keep is the venue's
**published** standard fee, written into TradeAgent itself with the page it was read from and the day,
and not into a file anybody can edit: its own judge charges it (see *Holding months back*), a fill on
TradeAgent paper pays it unless you set your own numbers, and a backtest the AI runs pays it for any fee
the AI did not state — with a slippage of 0.02% a fill that is TradeAgent's own assumption and is said to
be one. A fee or slippage the AI states is used instead, and the record of the run says which numbers
were the AI's and which were TradeAgent's.

A strategy also has to be about the instrument its data is of. One that says it trades `ES` is neither
tested nor judged on Binance's BTCUSDT bars: TradeAgent refuses, names both instruments, and charges
nothing for the attempt.

## If TradeAgent names runtimes.json, atas.json or costs.json

Almost nobody meets these two files. They exist for the case where a supplier changes something on
their own schedule — the command that installs an AI assistant, the folder ATAS keeps its add-ons in
— so that the fix is an edit rather than a new version of TradeAgent. If you have never edited
either, TradeAgent is using the settings it ships with and neither name will ever appear.

If you have, and one of them stops making sense to TradeAgent — a comma in the wrong place, a save
that did not finish — TradeAgent tells you and **stops**. It does not quietly go back to the settings
it ships with. That would be the worse of the two: the reason people edit these files is usually to
make TradeAgent *more* careful than it is by default, and silently restoring the shipped version of
that is exactly the moment nobody would notice.

So, concretely:

- **`runtimes.json`** — no AI assistant is offered and none will start. The Dashboard's *Agent
  runtime* row and the **Checks** page both say *"runtimes.json could not be read"*, with the reason.
- **`atas.json`** — TradeAgent does not go looking for ATAS at all, rather than looking in the
  folders it shipped with. Both ATAS rows say so, and **Reinstall the bridge** is not offered,
  because where it would put the bridge is the thing that cannot be read.
- **`costs.json`** — the AI keeps working, and TradeAgent stops being able to say what it costs. This
  one is deliberately gentler than the other two, because it only prices work that has already
  happened and stopping the AI over it would be the wrong trade. What it does mean is that your daily
  spending limit cannot be applied, and the AI card says exactly that — in words, *"TradeAgent's price
  list for the AI could not be read"*, since no page names a file. Note that a file which cannot
  be read is **not** the same as no file: with no file at all, the prices TradeAgent ships with
  apply and the limit works normally. A broken one is you having said something TradeAgent cannot
  make out, so it stops pricing rather than guessing which half you meant.

Either way the repair is the same and it is on screen: correct the file, or delete it. Deleting it
puts TradeAgent back on the settings it ships with. Nothing here needs a command prompt.

One thing `runtimes.json` cannot do, however it is written: make TradeAgent open something other
than a web page. The sign-in step opens your browser at whatever address the AI tool printed, and
that address is picked out by a rule in that file — so TradeAgent checks it before opening anything.
Only `http://` and `https://` addresses are opened, plus TradeAgent's own folders for the
*Open the AI's folder* and *Show the file* buttons. Anything else is turned down in the window, with
the address it turned down shown, so you can see what was wrong with the rule.

## Two behaviours that will look like faults, but are not

**"AI trading paused — an earlier order is unconfirmed."**
TradeAgent sent an order and then lost contact before hearing back. The order might have reached your
broker, or might not. Rather than guess — or worse, send it again and risk two positions — it stops,
asks your broker what actually happened, and continues once it knows. This is the single most
important thing this software does. Let it finish.

**Sometimes a line offers you no buttons, and says it is still sending.** *"TradeAgent is still
sending this order — still on the wire for 84s of a possible 50s. Wait for it to answer: it can still
reach the broker, so what ATAS shows right now is not its outcome."* That is not the software
doubting you. It is that the order can still arrive at your broker after you have finished looking,
so ATAS's book at this moment cannot tell you what happened to it. The two numbers are how long this
one has been going out against how long a single instruction can possibly take; past the second
figure something is wrong with the connection, and that is the moment to look at the platform. The
buttons come back on their own the moment the order is answered, without you doing anything.

**And if the platform answers after you have.** Your answer stays on the record — it is the only
account of what you saw — but the line comes back, flagged, with the platform's own words and its
order number beside yours: *"resolved by user: no such order exists — but ATAS then answered FILLED
for order 24681, 1 filled."* Trading pauses again until you have read it. This is rare and it means
exactly one thing: the two accounts of that order disagree, and the position is worth checking in
ATAS before anything else trades.

**And an order your platform stopped reporting.** Sometimes a line appears for an order TradeAgent did
hear back about — the platform took it, and the line shows the platform's own order number — and then
nothing more: ATAS never said it filled or was cancelled, and neither its order list nor its fills show
it any longer. About a minute and a half after the order was sent, TradeAgent stops waiting and asks
you, because on ATAS "no longer listed" does not prove it did not fill. Trading pauses until you
answer, as for any unconfirmed order. Look at that instrument in ATAS — its trades and your position —
type what you saw, and press **It was filled** or **It did not fill** (not *No order exists*: this
order did exist). If ATAS lists the order again first, TradeAgent takes ATAS's answer and the line goes
away on its own. One limit, said plainly: **It was filled** records what happened to the order, not the
fill itself, so its price and fees are not in the Performance numbers.

**It also does this after a crash or a power cut.** When TradeAgent starts, any order that was still
being sent when it last stopped is marked as unknown, trading is paused, and the Activity page says
so: *"1 order(s) were still being sent when TradeAgent last stopped. Trading is paused until you or
the platform confirm what happened to them."* That pause happens before anything else can trade, and
it is not skippable.

**An order refused for breaking a limit, or because prices went stale.**
Working as intended. TradeAgent will not size an order from an out-of-date price, and it will not
exceed a limit in force. The reason appears in Activity.

## What works, and what is not finished

Told plainly, because you are the one who would find out the hard way.

### Trading through ATAS works

It was walked, once, on a real Windows machine on 31 August, on a simulated account inside ATAS, with
no black window at any point:

1. The AI asked to buy. Nothing was sent — the mode was **Real, ask me first**, so TradeAgent held
   the order and told the AI *"The AI is asking permission to place an order."*
2. The window raised its amber bar — *"The AI is asking permission — 1 order waiting"*, with
   **Review the request** — and the Dashboard showed the order: buy 1, the instrument, the price,
   the time it was asked, and **Approve** and **Decline**.
3. **Approve** was pressed twice ("Confirm: place this order").
4. It reached ATAS and came back with ATAS's own order number. ATAS's own Trading Activity panel
   showed the position, independently of TradeAgent's record.
5. It was cancelled, and the book was checked afterwards from outside TradeAgent: no orders, no
   position.

That run is a record of what happened then: the per-order approval it went through has since been
removed (see *There is no per-order approval any more*).

Since then, the piece inside ATAS refuses to place an order at all unless it has first written down
the order's own reference where a crash cannot lose it. So "the order was sent but nobody wrote it
down" is not a state this can end up in.

### Still not finished

- **Nothing has ever been tried with real money**, by anyone, on purpose. Everything above was on a
  simulated account.
- **No strategy can be given capital yet.** The history TradeAgent downloads is Binance's archive, whose
  terms allow research and not live trading, so an allocation is refused for every strategy judged on it,
  in words that say why; backtests and paper go on. See *The terms the history came under*.
- **Fully automatic trading is not available on ATAS**, and the Checks page says so in those words.
  It needs two things proven — that your order reference survives the round trip, and that order
  history reaches far enough back to answer "what happened to this one". Until a platform confirms
  both, **Real, fully automatic** is withheld on ATAS; and in this version neither real-money mode can
  be in force on any platform (see *The four modes*).
- **The program of the Operations Director and the Research Director is not sandboxed by the operating
  system.** It is held in a job that
  dies with TradeAgent and given a short list of environment variables rather than a copy of the app's
  own, and the connection it trades over now knows which of the AI's roles is calling — but it still
  runs as you and can read and write what you can. While real-money trading is switched on TradeAgent
  will not start it at all; see *While real money is switched on, TradeAgent will not start the AI at
  all*. The positions a chief hires run in sealed workspaces instead, and none of them starts on a
  computer where TradeAgent has not proven that the seal holds.
- **The blue "Windows protected your PC" screen has not been walked.** Nobody has yet installed this
  from a browser download on a machine that treats it as downloaded.
- **Rolling an update back has never been tried**, nor has an update interrupted halfway.
- **The installer has not been tried on a brand-new computer** — only on machines that already had
  developer tools on them.
- **A strategy marked "paper-eligible" runs forward on paper, never with money.** When TradeAgent
  judges a strategy favourably over months it was never shown, and those months are not *later* than
  the day the strategy was frozen, the result is history the strategy may already have been written
  around — so TradeAgent records it as eligible for paper only, never as promoted. It may run forward on
  TradeAgent paper under the envelope (see *Letting TradeAgent run its own paper experiments*), and
  nobody can put money behind it.
- One of the two AI assistants has never been tested at all; only the other one has.
- **The daily spending limit is enforced against the supplier's published list prices, not against
  your bill.** Nobody has reconciled a day of TradeAgent's figures with an invoice from OpenAI. The
  prices were read from the supplier's page on 2026-10-02 and go stale on their schedule; a turn
  whose model the assistant did not name is charged at the model TradeAgent asked for (the dearest one
  only where TradeAgent cannot choose the model), and labelled as an estimate.
  If you know your real rate, the two boxes on the Owner page beat all of it. See *What it costs
  you, and the daily limit*.

The engineering record of exactly what is proven and what is not is in
[BUILD-STATUS.md](../BUILD-STATUS.md).

## Honestly, about making money

The person who built this for you would rather say it plainly: **do not expect this to be profitable.**
You are competing with firms whose computers sit inside the exchange and who pay for news feeds that
arrive before yours. An AI assistant on a laptop does not close that gap.

What this software is actually good at is being *safe and honest*: it will not place an order twice,
it will not trade when it cannot tell what your account holds, it stops instantly when you tell it to,
and it writes down everything it did. Treat it as something interesting to run in practice mode and
learn from. If you ever go to real money, go with the smallest size your broker allows, and read the
Activity page.

## If something goes wrong

1. Press **STOP AI TRADING** if you are unsure. It is one press, it is instant, and it is safe. Do
   this first; everything else can wait.
2. Go to **Checks** and press **Check everything**. It tests each part in turn and names any problem
   in plain words. These checks never change anything.
3. Read **Activity** — it is a plain-language history of what happened, including every refusal and
   its reason.
4. Press **Create support package** on the Checks page and send the file to whoever helps you. It
   contains logs only — no passwords, no keys — and **Show the file** opens the folder it went to.

If it is your *positions* you are unsure about rather than the software, your trading platform is
the answer: on ATAS, whatever ATAS shows is what is true; on TradeAgent paper, the platform is
TradeAgent's own paper book, shown on the Dashboard.

## Your records, and uninstalling

Everything TradeAgent keeps — your trading history, your settings, the AI's own work and notes — lives
in a folder in your own Windows account, not inside the program. Uninstalling TradeAgent leaves that
folder exactly where it is.

That is deliberate. An audit trail of what was traded and why is not something an uninstaller gets to
delete on your behalf. If you want it gone, delete it yourself.
