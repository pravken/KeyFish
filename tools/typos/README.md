# How the Russian typo model was made

`typos/ru-model.txt.gz` is read by `TypoModel.cs` and used by `TypoFixer.cs`. It has three parts.

**Word counts.** `wiki-words.py` counts the words and word pairs of the first part of a Russian Wikipedia dump (`ruwiki-20261201-pages-articles1.xml-p1p224167.bz2`, SHA-1 `6d4f700f165c4d5730f7c2972c3c33baf5d2cbd3`, from https://dumps.wikimedia.org): 66.6 million words. Words seen 20 times or more are kept, each count rounded to a quarter of a power of two. The sentences the model is tested on are left out.

**Pairs of words that may have lost the space between them** ("неможет"). A pair is kept if it was seen 20 times or more (60 for two words longer than three letters), much oftener than chance would have it (log(n·N/(a·b)) + log n > 6), and the two written together aren't met more often than apart in the KeyFish word list. A part of three letters or less must be a common small word.

**The decision.** A conditional logit picks the likeliest of the candidates `TypoFixer` finds; 960 small trees (gradient boosting, the average of 8 runs) say whether to fix the word or to leave it. Both were fitted on one half of the corrected typos of [ai-forever/spellcheck_benchmark](https://huggingface.co/datasets/ai-forever/spellcheck_benchmark) (MIT), with made slips of the finger added at a lower weight. The features are listed in `TypoModel.cs`.

Measured on the other half (3,543 typos, 102,593 right words), the rule of `TypoFixer` before and with the model:

| | before | with the model |
|---|---|---|
| typos fixed right | 50.7% | 57.5% |
| typos fixed wrongly | 1.1% | 1.9% |
| right words changed, per 1000 | 0.94 | 0.71 |
| missed spaces put back | 0% | 48.5% |

The file is distributed under [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/), as the text of Wikipedia is.

# The other languages

`TypoRule.cs` reads three kinds of files, for English, Ukrainian, Belarusian, Bulgarian, Macedonian, German, French, Spanish, Italian, Portuguese, Polish, Czech, Turkish and Greek:

- `<lang>-words.txt.gz`: which words are right and how often each is met. Words written in lower case 10 times or more in the beginning of a Wikipedia dump of December 2026, and the common words of `data/`. A line is the number of letters shared with the word before ("A" is none) and the rest of the word; the last line has the counts, a quarter of a power of two a step.
- `en-rule.txt.gz` and `any-rule.txt.gz`: a conditional logit that picks the likeliest word and 900 small trees that say whether to fix it. English has its own rule, the other 13 languages share one. Fitted on one half of the corrected typos of the GitHub Typo Corpus and UA-GEC with made slips added; the other half gives the numbers below.
- `<lang>-together.txt.gz`: words that lost a space ("alot") or an apostrophe ("dont", "cest"), for English, Ukrainian, Belarusian, French and Italian.

Measured through the program, on typos and texts not used for the fitting. "One slip" is a made slip of the finger; right words changed are per 1000, on sentences of Tatoeba and of Wikipedia:

| | one slip fixed right / wrongly | right words changed |
|---|---|---|
| English, with Windows' spell checker | 81.6% / 2.5% | 0.05, 0.14 |
| German | 86.2% / 1.7% | 0.11, 0.11 |
| Greek | 85.8% / 1.1% | 0.46, 0.23 |
| Spanish | 83.2% / 0.9% | 0.34, 0.18 |
| Portuguese | 82.6% / 0.9% | 0.17, 0.31 |
| Polish | 82.0% / 0.6% | 0.39, 0.17 |
| Czech | 81.8% / 0.9% | 0.26, 0.31 |
| Italian | 81.6% / 1.1% | 0.11, 0.14 |
| French | 81.0% / 1.0% | 0.14, 0.21 |
| Belarusian | 77.8% / 0.8% | 0.48, 0.21 |
| Ukrainian | 76.7% / 0.3% | 0.69, 0.26 |
| Turkish | 76.5% / 0.7% | 0.21, 0.51 |
| Bulgarian | 67.2% / 0.5% | 0.36, 0.30 |
| Macedonian | 66.4% / 0.2% | 0.16, 0.85 |

Real corrected typos of English (GitHub): 83.2% fixed right and 2.7% wrongly, before 77.9% and 7.5%.
