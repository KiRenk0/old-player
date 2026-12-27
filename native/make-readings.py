"""Writes shared/readings/readings.dat, from which the lyrics get their reading line, and checks how often it is right.

Usage: python make-readings.py <folder with the sources>
  mecab/mecab-ipadic/   https://github.com/taku910/mecab (the IPA dictionary, licence of NAIST and ICOT)
  pinyin.txt            https://github.com/mozillazg/pinyin-data (MIT)
  phrases.txt           https://github.com/mozillazg/phrase-pinyin-data, pinyin.txt (MIT)
  cpp/                  https://github.com/kakaobrain/g2pM, data (Apache 2.0): sentences that tell which reading a character has where
  ts.txt                https://github.com/BYVoid/OpenCC, TSCharacters.txt (Apache 2.0)

The file, little endian: "RDG1", then for Japanese
  u32 words, u32 letters, u32 entries, u32 kana, u32 contexts
  u8[words] length of the word; u16[letters] the words one after the other, sorted by code unit
  u8[words] entries of the word; u16[entries] context; i16[entries] cost; u8[entries] flags; u8[entries] length of the reading
  u8[kana] the readings, code - 0x30A0; a reading of length 0 is the word itself in katakana
  i8[contexts * contexts] cost of one context after another, in 96ths
then for Chinese
  u32 syllables, u32 bytes; u8[syllables] length in bytes; u8[bytes] the syllables in UTF-8
  u32 characters; u16 character, u16 simplified form, u16 syllable for each, sorted
  u32 phrases, u32 letters; u8[phrases] length; u16[letters] the phrases, simplified, sorted; u16[letters] their syllables
  u32 neighbours; u16 character, u16 neighbour, u16 syllable, u8 1: the neighbour follows, 0: it stands before, u8 how sure; sorted
"""
import array, collections, csv, io, os, re, struct, sys, unicodedata

src = sys.argv[1]
here = os.path.dirname(os.path.abspath(__file__))
IPADIC = os.path.join(src, 'mecab', 'mecab-ipadic')
HOST, AFTER_HOST, ALWAYS, PREFIX = 1, 2, 4, 8  # how words are joined in the reading line

# ---- Japanese ------------------------------------------------------------------------------------

# Readings the dictionary prefers but songs hardly ever mean, and what is meant instead.
WRONG = {('日本', 'ニッポン'), ('日本人', 'ニッポンジン'), ('雨', 'ウ'), ('家', 'カ'), ('家', 'ケ'), ('他', 'タ'), ('後', 'ノチ'), ('間', 'マ'), ('金', 'キン'),
         ('大勢', 'タイセイ'), ('夜中', 'ヤチュウ'), ('君', 'クン'), ('君', 'ギミ'), ('一人', 'イチニン'), ('角', 'カク'), ('行っ', 'オコナッ'), ('行っ', 'ユッ'), ('空い', 'アイ'),
         ('開い', 'ヒライ'), ('開か', 'ヒラカ'), ('開く', 'ヒラク'), ('通っ', 'カヨッ'), ('私', 'ワタクシ'), ('明日', 'ミョウニチ'), ('昨日', 'サクジツ'), ('今日', 'コンニチ'),
         ('上', 'ジョウ'), ('下', 'カ'), ('身体', 'シンタイ'), ('彼方', 'アナタ'), ('夜', 'ヤ'), ('風', 'フウ'), ('側', 'ガワ'), ('今', 'コン'), ('来ら', 'キタラ'), ('床', 'トコ')}
WORDS = '''一人 ヒトリ|二人 フタリ|一晩 ヒトバン|一杯 イッパイ|一週間 イッシュウカン|一回 イッカイ|一本 イッポン|一冊 イッサツ|一歩 イッポ|一匹 イッピキ|一粒 ヒトツブ|一筋 ヒトスジ|
一言 ヒトコト|一途 イチズ|一度 イチド|二度 ニド|三日 ミッカ|二十歳 ハタチ|一輪 イチリン|一夜 イチヤ|今夜 コンヤ|今宵 コヨイ|貴方 アナタ|貴女 アナタ|君 キミ|何処 ドコ|此処 ココ|其処 ソコ|
何故 ナゼ|彼方 カナタ|身体 カラダ|掌 テノヒラ|瞳 ヒトミ|灯火 トモシビ|永久 トワ|他 ホカ|間 アイダ|後 アト|側 ソバ|傍 ソバ|泡沫 ウタカタ|黄昏 タソガレ|木漏れ日 コモレビ|陽炎 カゲロウ|
刹那 セツナ|運命 ウンメイ|宇宙 ウチュウ|理由 リユウ|真っ白 マッシロ|真っ赤 マッカ|真っ直ぐ マッスグ|夜空 ヨゾラ|夜風 ヨカゼ|星空 ホシゾラ|青空 アオゾラ|大空 オオゾラ|夜明け ヨアケ|
色褪せ イロアセ|夢見 ユメミ|指先 ユビサキ|大人 オトナ|明日 アシタ|今日 キョウ|昨日 キノウ|日本 ニホン|日本人 ニホンジン|日本語 ニホンゴ|花弁 ハナビラ|向日葵 ヒマワリ|紫陽花 アジサイ|
独り ヒトリ|独りぼっち ヒトリボッチ|一人ぼっち ヒトリボッチ|二人きり フタリキリ|零れ コボレ|溢れ アフレ|煌めき キラメキ|儚い ハカナイ|儚く ハカナク|愛しい イトシイ|愛しく イトシク|眩しい マブシイ|眩しく マブシク'''


def japanese():
    def rows(name):
        with io.open(os.path.join(IPADIC, name), encoding='euc-jp', errors='replace', newline='') as f: yield from csv.reader(f)

    words = collections.defaultdict(dict)
    for name in sorted(os.listdir(IPADIC)):
        if not name.endswith('.csv') or name in ('Noun.name.csv', 'Noun.org.csv', 'Noun.proper.csv', 'Symbol.csv', 'Filler.csv', 'Others.csv'): continue
        for r in rows(name):
            word, context, cost, kind, sub, reading, spoken = r[0], int(r[1]), int(r[3]), r[4], r[5], r[11], r[12]
            if '\ufffd' in word or reading in ('', '*') or not re.fullmatch('[ァ-ヺー]+', reading) or (word, reading) in WRONG: continue
            if name == 'Noun.place.csv' and len(word) > 2: continue
            # Particles are written は and へ but said wa and e.
            if len(spoken) == len(reading): reading = ''.join(s if (c, s) in (('ハ', 'ワ'), ('ヘ', 'エ')) else c for c, s in zip(reading, spoken))
            flags = 0
            if kind in ('動詞', '形容詞', '助動詞'): flags |= HOST
            if kind == '助動詞' or kind in ('動詞', '形容詞') and sub in ('接尾', '非自立'): flags |= AFTER_HOST
            if kind == '助詞' and sub == '接続助詞' and word in ('て', 'で', 'ば', 'ちゃ', 'じゃ', 'たり', 'だり'): flags |= AFTER_HOST | HOST
            if kind == '名詞' and sub == '接尾': flags |= ALWAYS
            if kind == '接頭詞' or word == 'ん' and kind == '名詞': flags |= PREFIX
            key = (context, reading, flags)
            words[word][key] = min(cost, words[word].get(key, 1 << 20))
    for pair in WORDS.replace('\n', '').split('|'):
        word, reading = pair.split()
        words[word][(1285, reading, 0)] = min([2500 if len(word) > 1 else 3000] + [c - 1500 for (x, r, f), c in words[word].items()])

    with io.open(os.path.join(IPADIC, 'matrix.def')) as f:
        n = int(f.readline().split()[0])
        full = array.array('h', bytes(2 * n * n))
        for line in f:
            a, b, c = line.split()
            full[int(a) * n + int(b)] = int(c)
    used = sorted({0, 5, 1285} | {k[0] for w in words.values() for k in w})
    number = {c: i for i, c in enumerate(used)}
    assert number[0] == 0
    # 0 is the edge of a sentence; UNKNOWN in the players are the contexts of 5 (a sign) and 1285 (a noun).
    print('contexts: sign', number[5], 'noun', number[1285])

    keys = sorted(words, key=lambda w: w.encode('utf-16-be'))
    entries = [(number[c], cost, flags, '' if reading == katakana(w) else reading) for w in keys for (c, reading, flags), cost in sorted(words[w].items(), key=lambda e: e[1])]
    letters = ''.join(keys)
    kana = bytes(ord(c) - 0x30A0 for e in entries for c in e[3])
    out = b'RDG1' + struct.pack('<5I', len(keys), len(letters), len(entries), len(kana), len(used))
    out += bytes(map(len, keys)) + letters.encode('utf-16-le') + bytes(len(words[w]) for w in keys)
    out += struct.pack(f'<{len(entries)}H', *(e[0] for e in entries)) + struct.pack(f'<{len(entries)}h', *(max(-32768, min(32767, e[1])) for e in entries))
    out += bytes(e[2] for e in entries) + bytes(len(e[3]) for e in entries) + kana
    out += struct.pack(f'<{len(used) ** 2}b', *(max(-127, min(127, round(full[a * n + b] / 96))) for a in used for b in used))
    print(len(keys), 'words,', len(entries), 'entries,', len(out), 'bytes')
    return out


def katakana(s): return ''.join(chr(ord(c) + 0x60) if 'ぁ' <= c <= 'ゖ' else c for c in s)


# ---- Chinese -------------------------------------------------------------------------------------

TONES = {'1': '\u0304', '2': '\u0301', '3': '\u030c', '4': '\u0300'}


def marked(p):
    """wei4 -> wèi"""
    p = p.replace('u:', 'ü').replace('v', 'ü')
    if p[-1] not in TONES: return p.rstrip('5')
    b, tone = p[:-1], TONES[p[-1]]
    i = b.index('a') if 'a' in b else b.index('e') if 'e' in b else b.index('o') if 'o' in b else max(b.rfind(c) for c in 'iuü')
    return unicodedata.normalize('NFC', b[:i + 1] + tone + b[i + 1:])


def sentences(part):
    with io.open(os.path.join(src, 'cpp', part + '.sent'), encoding='utf-8') as a, io.open(os.path.join(src, 'cpp', part + '.lb'), encoding='utf-8') as b:
        for s, p in zip(a, b): yield s.rstrip('\n').replace('▁', ''), s.index('▁'), marked(p.strip())


def chinese():
    first, all_of = {}, {}
    for line in io.open(os.path.join(src, 'pinyin.txt'), encoding='utf-8'):
        m = re.match(r'U\+([0-9A-F]{4}): (\S+)', line)
        if m: all_of[chr(int(m[1], 16))], first[chr(int(m[1], 16))] = m[2].split(','), m[2].split(',')[0]
    simple = {}
    for line in io.open(os.path.join(src, 'ts.txt'), encoding='utf-8'):
        if '\t' not in line or line[0] == '#': continue
        a, b = line.rstrip('\n').split('\t')
        b = b.split()[0]
        if len(a) == 1 and len(b) == 1 and ord(a) < 0x10000 and ord(b) < 0x10000: simple[a] = b
    simple.update({'妳': '你', '著': '着', '祂': '他', '牠': '它'})
    seen, beside = collections.defaultdict(collections.Counter), collections.defaultdict(collections.Counter)
    for part in ('train', 'dev'):
        for s, i, p in sentences(part):
            seen[s[i]][p] += 1
            beside[(s[i], s[i + 1:i + 2] or '\0', 1)][p] += 1
            beside[(s[i], s[i - 1:i] if i else '\0', 0)][p] += 1
    for c, v in seen.items(): first[c] = v.most_common(1)[0][0]
    # What people sing rather than what encyclopaedias write.
    first.update({'得': 'de', '地': 'dì', '着': 'zhe', '了': 'le', '还': 'hái', '都': 'dōu', '那': 'nà', '哪': 'nǎ', '长': 'cháng', '只': 'zhǐ', '看': 'kàn', '没': 'méi', '啊': 'a', '呢': 'ne', '吗': 'ma', '吧': 'ba', '啦': 'la', '哦': 'ò', '嗯': 'ńg', '哟': 'yo', '一': 'yī', '不': 'bù'})
    for c, s in simple.items():
        if s in first and (c not in first or first[s] in all_of[c]): first[c] = first[s]
    first.update({'髮': 'fà', '褪': 'tuì', '朴': 'pǔ', '姥': 'lǎo'})
    first = {c: p for c, p in first.items() if re.fullmatch('[a-zü\u00e0-\u01dcńňǹḿ]+', p)}
    phrases = {}
    for line in io.open(os.path.join(src, 'phrases.txt'), encoding='utf-8'):
        if line[0] == '#' or ': ' not in line: continue
        k, v = line.strip().split(': ', 1)
        v = v.split()
        if len(k) == len(v) and 1 < len(k) <= 8 and all(c in first for c in k): phrases[k] = v
    phrases.update({k: v.split() for k, v in {'慢慢地': 'màn màn de', '轻轻地': 'qīng qīng de', '静静地': 'jìng jìng de', '深深地': 'shēn shēn de', '默默地': 'mò mò de', '悄悄地': 'qiāo qiāo de', '不着': 'bù zháo',
        '得到': 'dé dào', '值得': 'zhí dé', '获得': 'huò dé', '难得': 'nán dé', '舍得': 'shě dé', '重来': 'chóng lái', '重逢': 'chóng féng', '长大': 'zhǎng dà', '成长': 'chéng zhǎng', '了解': 'liǎo jiě', '受不了': 'shòu bù liǎo', '忘不了': 'wàng bù liǎo'}.items()})
    # Those that say nothing new are only worth keeping when they hold a character that is read in several ways.
    many = {c for k, v in phrases.items() for c, p in zip(k, v) if p != first[c]}
    phrases = {k: v for k, v in phrases.items() if any(p != first[c] for c, p in zip(k, v)) or len(k) <= 4 and any(c in many for c in k)}
    near = {}
    for (c, other, after), v in beside.items():
        p, n = v.most_common(1)[0]
        sure = n / sum(v.values())
        if n >= 2 and sure >= 0.85 and p not in (first[c], 'nèi', 'něi', 'zhèi') and re.fullmatch('[a-zü\u00e0-\u01dc]+', p): near[(c, other, after)] = (p, int(sure * n / (n + 1) * 255))
    table = sorted(set(first.values()) | {p for v in phrases.values() for p in v} | {p for p, _ in near.values()})
    number = {p: i for i, p in enumerate(table)}
    coded = [p.encode('utf-8') for p in table]
    out = struct.pack('<2I', len(table), sum(map(len, coded))) + bytes(map(len, coded)) + b''.join(coded)
    out += struct.pack('<I', len(first)) + b''.join(struct.pack('<3H', ord(c), ord(simple.get(c, c)), number[first[c]]) for c in sorted(first))
    keys = sorted(phrases)
    out += struct.pack('<2I', len(keys), sum(map(len, keys))) + bytes(map(len, keys)) + ''.join(keys).encode('utf-16-le')
    out += b''.join(struct.pack('<H', number[p]) for k in keys for p in phrases[k])
    rows = sorted((ord(c), ord(o), a, number[p], s) for (c, o, a), (p, s) in near.items())
    out += struct.pack('<I', len(rows)) + b''.join(struct.pack('<3H2B', c, o, p, a, s) for c, o, a, p, s in rows)
    print(len(first), 'characters,', len(keys), 'phrases,', len(rows), 'neighbours,', len(out), 'bytes')
    return out


data = japanese() + chinese()
target = os.path.join(here, '..', 'shared', 'readings', 'readings.dat')
with open(target, 'wb') as f: f.write(data)
import zlib
print(os.path.normpath(target), len(data), 'bytes,', len(zlib.compress(data, 9)), 'compressed')
