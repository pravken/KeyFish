# Word and word pair counts of Russian Wikipedia (CC BY-SA 4.0), for the typo fixes.
#   python -I wiki-words.py ruwiki-latest-pages-articles1.xml-p1p224167.bz2 out.npz [sentences to leave out, one a line]
# The last file has the sentences TypoFixer is tested on, letters only: a test must not count its own text
import sys, re, bz2, html, time, collections, itertools
from multiprocessing import Pool

LETTERS = 'абвгдежзийклмнопрстуфхцчшщъыьэюя'
WORD = re.compile('[' + LETTERS + ']+$')
PAGE = re.compile(r'<ns>(\d+)</ns>.*?<text[^>]*>(.*?)</text>', re.S)
TEMPLATE = re.compile(r'\{\{[^{}]*\}\}')
TABLE = re.compile(r'\{\|.*?\|\}', re.S)
REF = re.compile(r'<ref[^>]*/>|<ref.*?</ref>|<(math|code|source|syntaxhighlight|gallery|pre|timeline|score)\b.*?</\1>|<!--.*?-->', re.S)
FILE = re.compile(r'\[\[(?:Файл|File|Изображение|Image|Категория|Category|[a-z-]{2,12}):[^\[\]]*(?:\[\[[^\[\]]*\]\][^\[\]]*)*\]\]', re.I)
LINK = re.compile(r'\[\[(?:[^\[\]|]*\|)?([^\[\]|]*)\]\]')
URL = re.compile(r'\[https?:\S+\s*([^\]]*)\]|https?:\S+')
STRIP = '([{"«„.,!?:;)]}»“…”\''


def plain(text):
    t = html.unescape(html.unescape(text))
    t = REF.sub(' ', t)
    for _ in range(6):
        t, n = TEMPLATE.subn(' ', t)
        if not n: break
    t = TABLE.sub(' ', t)
    t = FILE.sub(' ', t)
    t = LINK.sub(r'\1', t)
    t = URL.sub(r'\1', t)
    t = re.sub(r'<[^>]+>', ' ', t).replace("'''", '').replace("''", '').replace('́', '').replace(' ', ' ')
    # Lines of prose only: no headings, lists of names, table scraps
    return [l for l in t.split('\n') if len(l) > 60 and l[0] not in '=|!{}*#:;' and '|' not in l]


LEFT_OUT = set()


def start(file):
    if file:
        LEFT_OUT.update(open(file, encoding='utf-8').read().split('\n'))
        LEFT_OUT.discard('')


def count(pages):
    words, pairs, skipped = collections.Counter(), collections.Counter(), 0
    for page in pages:
        for line in plain(page):
            for sentence in re.split(r'(?<=[.!?…])\s+', line):
                s = sentence.lower().replace('ё', 'е')
                if LEFT_OUT and ''.join(c for c in s if c in LETTERS) in LEFT_OUT:
                    skipped += 1
                    continue
                before = '<s>'
                for raw in s.split():
                    if raw in '—–-': continue
                    w = raw.strip(STRIP)
                    w = w if w and WORD.match(w) else '<u>'
                    words[w] += 1
                    pairs[before, w] += 1
                    before = w if raw[-1] not in ',;:!?.' else '<u>' if raw[-1] in ',;:' else '<s>'
                words['<s>'] += 1
    return words, pairs, skipped


def pages(file):
    buffer, batch = [], []
    with bz2.open(file, 'rt', encoding='utf-8', errors='replace') as f:
        for line in f:
            if '<page>' in line: buffer = []
            buffer.append(line)
            if '</page>' in line:
                m = PAGE.search(''.join(buffer))
                if m and m.group(1) == '0' and not m.group(2).lower().startswith(('#redirect', '#перенаправление')): batch.append(m.group(2))
                if len(batch) >= 200:
                    yield batch
                    batch = []
    yield batch


if __name__ == '__main__':
    import numpy as np
    sys.stdout.reconfigure(encoding='utf-8')
    began = time.time()
    words, pairs, skipped, n = collections.Counter(), collections.Counter(), 0, 0
    with Pool(12, start, (sys.argv[3] if len(sys.argv) > 3 else None,)) as pool:
        for w, p, s in pool.imap_unordered(count, pages(sys.argv[1])):
            words.update(w)
            pairs.update(p)
            skipped += s
            n += 1
            if n % 100 == 0:
                print(n * 200, 'pages', sum(words.values()), 'words', int(time.time() - began), 's', flush=True)
            # Pairs seen once by now will hardly become frequent, and there are too many of them
            if n % 400 == 0: pairs = collections.Counter({k: v for k, v in pairs.items() if v > 1})
    names = ['<s>', '<u>'] + sorted(w for w in words if w[0] != '<')
    ids = {w: i for i, w in enumerate(names)}
    keys = np.array([ids[a] * len(names) + ids[b] for a, b in pairs], np.int64)
    counts = np.array(list(pairs.values()), np.int64)
    order = np.argsort(keys)
    none = np.zeros(1, np.uint64)
    np.savez(sys.argv[2], cnt=np.array([words[w] for w in names]), bk=keys[order], bc=counts[order], tk=none, tc=none.astype(np.int64), words=np.array(names))
    print(n * 200, 'pages', sum(words.values()), 'words', len(names), 'different', len(pairs), 'pairs', skipped, 'sentences left out', int(time.time() - began), 's')
