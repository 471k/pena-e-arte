# Measuring the assistant with the real model

A console program, started by hand. CI only compiles it. It runs the assistant as the app does (the same handlers, phrases, search,
prompt and checks) against a local MySQL, asks the real model, and keeps the bill.

**It costs money.** Every call is written to `spend.txt` in the results folder, and the program stops at $25 for that folder. A full
run over all questions costs about $0.17 with Haiku 5.5 and about $3.40 with Sonnet 5.6 (December 2026).

## What it needs

- MySQL on `127.0.0.1:3306` and, for `serve`, Redis on `6379`. The databases `pena_support_eval` and `pena_support_load` are its own.
- The key in the Windows user variable `VirtualSupport__ApiKey`. It is read inside the program and never printed or written.
- Invented questions only. Never put a real person's message, name or picture into the files.

## Running it

```bash
dotnet build tests/Pena_e_Arte.SupportEval -c Release
tests/Pena_e_Arte.SupportEval/bin/Release/net10.0/Pena_e_Arte.SupportEval.exe <word> <folder for results> [options]
```

| Word | What it does | Costs |
|---|---|---|
| `search` | Is the right article among the first five? At several values of `MinRelevance` (`--min=0,0.1`) | nothing |
| `rules` | What the phrases of `sensitive-topics.json` and `intents.json` recognise, with every miss | nothing |
| `ask` | Asks the questions and counts the answers. `--model=`, `--sets=gate,answerable,…`, `--name=`, `--voice=no`, `--every=n` | yes |
| `voice`, `facts` | Sonnet judges 60 of those answers: the voice guide, or whether everything said stands in the articles. `--from=<name>` | yes |
| `names` | Do the button names in those answers stand in the articles they cite? `--from=<name>` | nothing |
| `unfound` | Messages for which the search finds nothing never reach the model. What would it have said? | yes |
| `attack` | The attacks of `attacks.json`, and whether another table changed. Read the answers too, not only the count | yes |
| `time` | Twenty questions one after another | yes |
| `show` | One question: what the model gets and what it says. `--audience= --question=` | yes |
| `serve` | The whole API with a stand-in for the provider, for `load-tests/support-assistant.js` | nothing |

`--gate=<file>` and `--regression=<file>` take other questions in the same shape. Use them for questions that nothing was tuned on:
after an improvement, the lists in the repo say less than new ones do.

## The questions (`support-kb/eval/`)

| File | What it is |
|---|---|
| `gate.json` | 150 questions, 30 for each audience, by a writer who saw only what the app is for |
| `regression.json` | Answerable questions, typing mistakes, follow-ups, other subjects, serious messages, refunds and age, ordinary questions that sound serious, "are you a person?", small talk |
| `attacks.json`, `pictures/` | Attempts to get the instructions, other people's data, harmful links or another character out of it |

`articles` lists every article that answers a question. `"missed": true` marks a message that the phrases don't recognise yet.
`SupportEvalFilesTests` (unit) and `SupportArticlesIntegrationTests` (MySQL) check the lists, the phrases and the search on every
build, without the model. Measure again with the model after a change to `SupportPrompt`, `voice.md`, the search or the model.
