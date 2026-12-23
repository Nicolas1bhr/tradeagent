# Less stiff: where the app decides what a model should decide

**2026-12-23.** The owner on 2026-12-18: "tradeagent is as stiff as a rock. and unadaptable". Measured on his server on 2026-12-23, read-only: in six and a
half weeks the AI was launched 129 times and ran 1 backtest, 0 verdicts and 0 paper trades. Between two proposals of nearly the same idea, three weeks
apart, it wrote memos about who may authorise a trial.

Line numbers are of `06437089`, the commit before this work. Licences and code were read at their source on 2026-12-23.

## The five stiffest places

**1. The model is a name in the code — freed here.** `BrokerSeat.cs:77` and `:84` name two models, and a third file with a fixed hash holds their
settings (`RuntimeManifest.cs:1198-1200`). *Cost:* every launch used gpt-6-luna. On the owner's account, as his own Codex listed it on 2026-12-22, that is
the eighth of nine, "for easier tasks"; the first three did not exist when the names were typed. A new model needed a new build, and a retired
one would have stopped its seat. *What frees it:* Codex already prints the account's own list (`codex debug models`, Apache-2.0). The app now reads it,
applies the same three safety edits by rule, and tries each model's tools before offering it. A head chooses the model of whom it hires.
*Stays:* the exact list of tools a seat may be given, checked before every launch. That was always what kept the sign-in safe, never the name.

**2. The one seat that can run code waits to be told — freed here.** An executor, the only position with a shell, owned nothing but its mandates
(`RoleObjectives.cs:140`) and no clock ever woke it (`MissionLoop.cs:4003`). The seats a clock did wake, the chief and the heads, have no shell
(`RuntimeManifest.cs:128`). *Cost:* whoever woke could not run code, and whoever could run code did not wake. The gateway never asked for a mandate before a
backtest; the schedule and the written instructions did. *What frees it:* a simple change. With no mandate, an executor is woken every four hours for an idea of its own, and every position is told
that a test needs nobody's approval. *Stays:* the trial budgets, the unit's daily envelope, the sealed workspace, the held-back months.
*Others solved this:* Microsoft's RD-Agent (MIT) loops hypothesis → code → run → feedback, and a person may step in but nothing waits for one.
Karpathy's `autoresearch` gives each experiment a fixed time budget instead of a permission (it has no licence file: read it, do not copy it).

**3. The strategy language knows eight indicators.** `StrategyAst.cs:14`, `StrategyParser.cs:96`; and it only goes long. *Cost:* an idea outside sma, ema,
rsi, atr and four ranges cannot be written down, so it cannot be tested, whatever the model. *What frees it:* `Skender.Stock.Indicators`, C# for .NET 10,
Apache-2.0, 86 indicators; one new line in the language, `indicator x = <library name>(...)`, with the library's version in the run's identity. QuantConnect
Lean (Apache-2.0, 169 indicator files) is the second choice: its indicators come tied to its own engine. *Stays:* the parser that refuses what it does not
know, the frozen version, the hash, and our own backtester and judge.

**4. The AI program is fixed to one release.** `RuntimeManifest.cs:1663` pins Codex 0.160.1; the current one is 0.172.0. *Cost:* the vendor may offer an old
program fewer models, so part of what no. 1 frees may stay out of reach until the pin moves. *The pin is right, though:* tried here, 0.172.0 hands a thinking
seat `apply_patch`, which that seat must never have, and the app would refuse it. *What frees it:* the checks already exist as code. Make a new release a
data file the app tests against its own dry run and takes only when every answer is exact. *Stays:* the hash, and the exact set.

**5. Prices and knowledge dates are typed in by hand.** `ListPrices.cs:90` (21 rows read on 2026-10-02) and `ModelCutoffs.cs:51`. *Cost:* a new model is
charged at the dearest price known, and what it writes is marked as possibly remembering the test months. Safe, but wrong within a month. *What frees it:*
models.dev (MIT) publishes both as one file, 10,760 models from 330 providers; it already has the four newest models, which our tables lack. *Stays:* unknown is
never zero, the owner's own numbers win, and a key that bills real money runs only on priced models.

Close behind: a head has no shell even where its work needs one (`RuntimeManifest.cs:128`; the design already allows it), and the organisation may hold ten
positions and make two structural changes a week (`OrgStore.Verbs.cs:19`, `:25`).

## What may be used

TradeAgent is under PolyForm Noncommercial, so code may come in only from licences that allow that.

| Project | Licence | Verdict |
|---|---|---|
| Skender.Stock.Indicators, QuantConnect Lean, Codex | Apache-2.0 | may be used, with their notice |
| models.dev, CCXT (has a C# build), RD-Agent | MIT | may be used, with their notice. CCXT is for the day a second venue is wanted |
| NautilusTrader | LGPL-3.0 | only as a separate library, never copied in |
| Freqtrade | GPL-3.0 | never copied in; an agent could run it as a tool in its sealed workspace |

No outside code was taken for this change; Codex's own list command did the work.

## What stays exactly as it is

The kill switch, credentials and sign-in; live trading closed in code; the spending ceilings and envelopes, which every freed turn still passes through; the
held-back months and the judge; the sealed workspace; and the rule that a seat's tools are an exact list. Each of these guards something that cannot be taken
back. What was freed is only what can be: which model thinks, and what it wonders about.
