"""How many words of a text were heard right. Names compared loosely; numbers and ß treated kindly."""
import difflib
import re

_ONES = ["null", "eins", "zwei", "drei", "vier", "fünf", "sechs", "sieben", "acht", "neun", "zehn", "elf", "zwölf",
         "dreizehn", "vierzehn", "fünfzehn", "sechzehn", "siebzehn", "achtzehn", "neunzehn"]
_TENS = ["", "", "zwanzig", "dreißig", "vierzig", "fünfzig", "sechzig", "siebzig", "achtzig", "neunzig"]
_EN_ONES = ["zero", "one", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten", "eleven", "twelve",
            "thirteen", "fourteen", "fifteen", "sixteen", "seventeen", "eighteen", "nineteen"]
_EN_TENS = ["", "", "twenty", "thirty", "forty", "fifty", "sixty", "seventy", "eighty", "ninety"]
NAME_ALIKE = 0.6


def number_de(n, last=True):
    if n < 20:
        return "ein" if n == 1 and not last else _ONES[n]
    if n < 100:
        ones = n % 10
        return (number_de(ones, False) + "und" if ones else "") + _TENS[n // 10]
    if n < 1000:
        return number_de(n // 100, False) + "hundert" + (number_de(n % 100, last) if n % 100 else "")
    head = number_de(n // 1000, False) + "tausend"
    return head + (number_de(n % 1000, last) if n % 1000 else "")


def number_en(n):
    if n < 20:
        return _EN_ONES[n]
    if n < 100:
        return _EN_TENS[n // 10] + (_EN_ONES[n % 10] if n % 10 else "")
    if n < 1000:
        return _EN_ONES[n // 100] + "hundred" + (number_en(n % 100) if n % 100 else "")
    return number_en(n // 1000) + "thousand" + (number_en(n % 1000) if n % 1000 else "")


def _spelled(token, language):
    if not token.isdigit() or len(token) > 6:
        return token
    n = int(token)
    if language == "en":
        if 1100 <= n <= 1999:  # a year
            return number_en(n // 100) + (number_en(n % 100) if n % 100 else "hundred")
        return number_en(n)
    if 1100 <= n <= 1999:
        return number_de(n // 100, False) + "hundert" + (number_de(n % 100) if n % 100 else "")
    return number_de(n)


def words(text, language="de"):
    text = re.sub(r"(?<=\d)[.,](?=\d{3}\b)", "", text.lower())  # 1.000
    text = re.sub(r"['’]", "", text)
    return [_spelled(t, language).replace("ß", "ss") for t in re.findall(r"[^\W_]+", text)]


def _ratio(a, b):
    return difflib.SequenceMatcher(None, a, b, autojunk=False).ratio()


def _skeleton(word):
    """How a name sounds, roughly: its consonants, with the ways to write one sound made the same ("Kael" heard as
    "Cale" or "Kyle")."""
    for written, sound in (("ph", "f"), ("ch", "x"), ("ck", "k"), ("c", "k"), ("q", "k"), ("v", "f"), ("z", "s")):
        word = word.replace(written, sound)
    head, tail = word[:1], re.sub(r"[aeiouyäöüjh]", "", word[1:])
    return re.sub(r"(.)\1+", r"\1", head + tail)


def _alike(name, heard):
    if _ratio(name, heard) >= NAME_ALIKE:
        return True
    key = _skeleton(name)
    return len(key) >= 2 and abs(len(name) - len(heard)) <= 2 and key == _skeleton(heard)


def share(text, heard, names=(), language="de"):
    """The share of the text's words that were heard, 0 to 1. Words heard on top count against it."""
    want, got = words(text, language), words(heard, language)
    if not want:
        return 1.0 if not got else 0.0
    loose = {w for name in names for w in words(name, language)}
    right = extra = 0
    matcher = difflib.SequenceMatcher(None, want, got, autojunk=False)
    for op, i1, i2, j1, j2 in matcher.get_opcodes():
        a, b = want[i1:i2], got[j1:j2]
        if op == "equal" or (a and b and "".join(a) == "".join(b)):  # "zusammen gesetzt"
            right += len(a)
            continue
        free = list(b)
        for i, word in enumerate(a):
            name = word if word in loose else word[:-1] if word.endswith("s") and word[:-1] in loose else None
            if name is None:
                continue
            # a name may be heard as one or two words, spelled its own way
            spots = [(_ratio(word, "".join(free[k:k + size])), -size, k)
                     for size in (1, 2) for k in range(len(free) - size + 1)
                     if _alike(word, "".join(free[k:k + size]))]
            if spots:
                _, size, k = max(spots)
                right += 1
                del free[k:k - size]
        missing = len(a) - (len(b) - len(free))
        extra += max(0, len(free) - max(0, missing))
    return round(right / (len(want) + extra), 3)
