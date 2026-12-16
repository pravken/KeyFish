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
