"""Builds src/FixErrors.Core/Letters.bin: how likely letters follow each other in Ukrainian, English and Polish.

Used by the layout fix to tell "ghbdsn" (typed in the wrong layout) from a real word.
Input: sentence lists from https://tatoeba.org (CC-BY 2.0 FR), in the folder given as argument:
    https://downloads.tatoeba.org/exports/per_language/<ukr|eng|pol>/<..>_sentences.tsv.bz2
Output: for each language a table [a][b][c] of -ln P(c | a, b) in steps of 1/16, one byte each.
Letter 0 is the edge of a word. Polish is stored without its accents.

    python -I build.py <folder with the .bz2 files> <output file>
"""
import bz2, math, random, re, sys, unicodedata
from collections import Counter

UK = "абвгґдеєжзиіїйклмнопрстуфхцчшщьюя'"
LATIN = "abcdefghijklmnopqrstuvwxyz"
MAX_SENTENCES = 250_000


def words(folder, code):
    with bz2.open(f"{folder}/{code}.tsv.bz2", "rt", encoding="utf-8") as file:
        lines = [line.rstrip("\n").split("\t")[2] for line in file]
    random.Random(1).shuffle(lines)
    alphabet = UK if code == "ukr" else LATIN
    pattern = re.compile(f"[{alphabet}]+")
    for line in lines[:MAX_SENTENCES]:
        line = line.lower().replace("’", "'")
        if code == "pol":
            line = unicodedata.normalize("NFD", line.replace("ł", "l"))
            line = "".join(ch for ch in line if not unicodedata.combining(ch))
        yield [w.strip("'") for w in pattern.findall(line) if w.strip("'")]


def table(sentences, alphabet):
    size = len(alphabet) + 1
    index = {ch: i + 1 for i, ch in enumerate(alphabet)}
    three, two, two_context, one, total = Counter(), Counter(), Counter(), Counter(), 0
    for sentence in sentences:
        for word in sentence:
            a = b = 0
            for c in [index[ch] for ch in word] + [0]:
                three[a, b, c] += 1
                two[b, c] += 1
                one[c] += 1
                total += 1
                a, b = b, c
    three_context = Counter()
    for (a, b, _), n in three.items(): three_context[a, b] += n
    for (b, _), n in two.items(): two_context[b] += n
    out = bytearray()
    for a in range(size):
        for b in range(size):
            for c in range(size):
                p1 = (one[c] + 0.5) / (total + 0.5 * size)
                p2 = (two[b, c] + 2 * p1) / (two_context[b] + 2)
                p3 = (three[a, b, c] + 2 * p2) / (three_context[a, b] + 2)
                out.append(min(255, round(-math.log(p3) * 16)))
    return bytes(out)


if __name__ == "__main__":
    folder, output = sys.argv[1:]
    data = b"".join(table(words(folder, code), UK if code == "ukr" else LATIN) for code in ("ukr", "eng", "pol"))
    with open(output, "wb") as file: file.write(data)
    print(len(data), "bytes")
