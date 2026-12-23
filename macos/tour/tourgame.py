"""A game of our own for the tour: the smallest Wii disc image that Dolphin starts. It calls itself RMCP01, and its program
shows the picture that lies at PICTURE in memory: "NO PACK" on red, unless the pack's Riivolution file loads another one
there, the way the real packs load their Loader.pul. Nothing in it comes from a game. So the pack's picture on screen says:
Play started Dolphin, Dolphin runs this Mac's kind of code, and it found the disc and the pack.
"""
import struct

LOADER, PROGRAM, PICTURE = 0x81200000, 0x80004000, 0x80005000
SCREEN = 0x00800000  # where the program draws, as the screen's hardware counts
WIDE, HIGH = 80, 60  # the picture's cells, 8x8 dots each
BLACK, WHITE, GREEN, RED = range(4)
COLORS = [0x10801080, 0xEB80EB80, 0x91369122, 0x515A51F0]
LETTERS = {
    "A": "01110 10001 10001 11111 10001 10001 10001", "B": "11110 10001 10001 11110 10001 10001 11110",
    "C": "01110 10001 10000 10000 10000 10001 01110", "E": "11111 10000 10000 11110 10000 10000 11111",
    "I": "01110 00100 00100 00100 00100 00100 01110", "K": "10001 10010 10100 11000 10100 10010 10001",
    "L": "10000 10000 10000 10000 10000 10000 11111", "M": "10001 11011 10101 10101 10001 10001 10001",
    "N": "10001 11001 10101 10011 10001 10001 10001", "O": "01110 10001 10001 10001 10001 10001 01110",
    "P": "11110 10001 10001 11110 10000 10000 10000", "S": "01111 10000 10000 01110 00001 00001 11110",
    "T": "11111 00100 00100 00100 00100 00100 00100", "U": "10001 10001 10001 10001 10001 10001 01110",
    "1": "00100 01100 00100 00100 00100 00100 01110", " ": "00000 " * 7,
}


def picture(back, *lines):
    cells = bytearray([back]) * (WIDE * HIGH)
    for n, line in enumerate(lines):
        left, top = (WIDE - 6 * len(line)) // 2, 16 + 12 * n
        for place, letter in enumerate(line):
            for y, row in enumerate(LETTERS[letter].split()):
                for x, dot in enumerate(row):
                    if dot == "1":
                        cells[(top + y) * WIDE + left + 6 * place + x] = WHITE
    return bytes(cells)


class Code:
    """The few PowerPC instructions this needs. Places to jump to are names."""

    def __init__(self):
        self.words, self.names, self.jumps = [], {}, []

    def name(self, name):
        self.names[name] = len(self.words) * 4

    def d(self, op, a, b, low):  # two registers and a number of 16 bits
        self.words.append(op << 26 | a << 21 | b << 16 | low & 0xFFFF)

    def li(self, to, number): self.d(14, to, 0, number)
    def addi(self, to, a, number): self.d(14, to, a, number)
    def mulli(self, to, a, number): self.d(7, to, a, number)
    def lwz(self, to, at, a): self.d(32, to, a, at)
    def stw(self, what, at, a): self.d(36, what, a, at)
    def stb(self, what, at, a): self.d(38, what, a, at)
    def cmpwi(self, a, number): self.d(11, 0, a, number)

    def load(self, to, number):  # all 32 bits of it
        self.d(15, to, 0, number >> 16)
        self.d(24, to, to, number)

    def x(self, what, a, b, op):  # three registers
        self.words.append(31 << 26 | what << 21 | a << 16 | b << 11 | op << 1)

    def add(self, to, a, b): self.x(to, a, b, 266)
    def lwzx(self, to, a, b): self.x(to, a, b, 23)
    def lbzx(self, to, a, b): self.x(to, a, b, 87)
    def stwx(self, what, a, b): self.x(what, a, b, 151)
    def mtctr(self, a): self.x(a, 9, 0, 467)
    def time(self, to): self.x(to, 12, 8, 371)

    def bits(self, to, a, turn, first, last): self.words.append(21 << 26 | a << 21 | to << 16 | turn << 11 | first << 6 | last << 1)
    def right(self, to, a, by): self.bits(to, a, 32 - by, by, 31)
    def left(self, to, a, by): self.bits(to, a, by, 0, 31 - by)
    def back(self): self.words.append(0x4E800020)

    def jump(self, name, how=0x48000000):
        self.jumps.append((len(self.words), name))
        self.words.append(how)

    def if_equal(self, name): self.jump(name, 0x41820000)
    def if_not(self, name): self.jump(name, 0x40820000)
    def again(self, name): self.jump(name, 0x42000000)  # as often as mtctr said

    def done(self):
        for place, name in self.jumps:
            self.words[place] |= self.names[name] - place * 4 & (0x3FFFFFC if self.words[place] >> 26 == 18 else 0xFFFC)
        return struct.pack(f">{len(self.words)}I", *self.words)


def loader():
    """The disc's own loader. The console asks it for init, main and close, then calls main until it says 0:
    each time it names an address, a length and a place on the disc (divided by 4) to load."""
    notes, c = LOADER + 0x400, Code()
    c.load(6, LOADER)
    for register, part in (3, "init"), (4, "main"), (5, "close"):
        c.jump(part, 14 << 26 | 7 << 21 | 6 << 16)  # addi 7, 6, <where the part is>: put right below
        c.stw(7, 0, register)
    c.name("init")
    c.back()
    c.name("main")
    c.load(6, notes)
    c.lwz(7, 0, 6)
    c.addi(8, 7, 1)
    c.stw(8, 0, 6)
    for step, part in enumerate(["where", "header", "program"]):
        c.cmpwi(7, step)
        c.if_equal(part)
    c.li(3, 0)
    c.back()

    def ask(*address_length_place):
        for register, prepare in zip((3, 4, 5), address_length_place):
            prepare(8)
            c.stw(8, 0, register)
        c.li(3, 1)
        c.back()

    c.name("where")  # the disc's header knows where the program is
    ask(lambda r: c.addi(r, 6, 0x20), lambda r: c.li(r, 0x20), lambda r: c.li(r, 0x420 >> 2))
    c.name("header")  # the program's header
    ask(lambda r: c.addi(r, 6, 0x40), lambda r: c.li(r, 0x100), lambda r: c.lwz(r, 0x20, 6))
    c.name("program")  # its only part

    def place(r):
        c.lwz(r, 0x40, 6)
        c.right(r, r, 2)
        c.lwz(9, 0x20, 6)
        c.add(r, r, 9)

    ask(lambda r: c.lwz(r, 0x40 + 0x48, 6), lambda r: c.lwz(r, 0x40 + 0x90, 6), place)
    c.name("close")  # where the program starts
    c.load(6, notes)
    c.lwz(3, 0x40 + 0xE0, 6)
    c.back()
    for spot, part in c.jumps[:3]:
        c.words[spot] |= c.names[part]
    c.jumps = c.jumps[3:]
    code = c.done()
    return b"2026/12/22".ljust(16, b"\0") + struct.pack(">4I", LOADER, len(code), 0, 0) + code


def program():
    screen = [  # the video hardware's registers for 640x480
        0x0F060001, 0x476901AD, 0x02EA5140, 0x00030018, 0x00020019, 0x410C410C, 0x40ED40ED, 0x10000000 | SCREEN >> 5,
        0x00000000, 0x10000000 | SCREEN + 1280 >> 5, 0x00000000, 0x00000000, 0x010701AE, 0x00010001, 0x00010001, 0x00010001,
        0x00000000, 0x00000000, 0x28500100, 0x1AE771F0, 0x0DB4A574, 0x00C1188E, 0xC4C0CBE2, 0xFCECDECF,
        0x13130F08, 0x00080C0F, 0x00FF0000, 0x00000000, 0x02800000, 0x000000FF, 0x00FF00FF, 0x00FF00FF,
    ]
    tables, c = PICTURE - 0x100, Code()
    c.load(9, tables)
    c.load(4, 0xCC002000)
    c.li(5, len(screen))
    c.mtctr(5)
    c.li(6, 0)
    c.addi(10, 9, 4 * len(COLORS))
    c.name("registers")
    c.lwzx(7, 10, 6)
    c.stwx(7, 4, 6)
    c.addi(6, 6, 4)
    c.again("registers")
    c.load(10, PICTURE)
    c.name("forever")
    # A white mark that moves along the bottom shows on two pictures that the program is still running.
    c.li(5, WIDE)
    c.mtctr(5)
    c.addi(6, 10, 56 * WIDE)
    c.li(7, BLACK)
    c.name("clear")
    c.stb(7, 0, 6)
    c.addi(6, 6, 1)
    c.again("clear")
    c.time(5)
    c.bits(5, 5, 32 - 23, 26, 31)  # 0 to 63, seven a second
    c.add(5, 5, 10)
    c.li(7, WHITE)
    c.stb(7, 56 * WIDE + 8, 5)
    c.load(3, 0xC0000000 | SCREEN)
    c.li(4, 0)
    c.name("line")
    c.right(5, 4, 3)
    c.mulli(5, 5, WIDE)
    c.add(6, 10, 5)
    c.li(5, 320)
    c.mtctr(5)
    c.li(7, 0)
    c.name("two dots")
    c.right(8, 7, 2)
    c.lbzx(8, 6, 8)
    c.left(8, 8, 2)
    c.lwzx(8, 9, 8)
    c.stw(8, 0, 3)
    c.addi(3, 3, 4)
    c.addi(7, 7, 1)
    c.again("two dots")
    c.addi(4, 4, 1)
    c.cmpwi(4, 480)
    c.if_not("line")
    c.jump("forever")
    code = c.done().ljust(tables - PROGRAM, b"\0") + struct.pack(f">{len(COLORS) + len(screen)}I", *COLORS, *screen)
    code = code.ljust(PICTURE - PROGRAM, b"\0") + picture(RED, "NO PACK")
    header = bytearray(0x100)
    for at, number in (0x00, 0x100), (0x48, PROGRAM), (0x90, len(code)), (0xE0, PROGRAM):
        struct.pack_into(">I", header, at, number)
    return bytes(header) + code


def disc():
    image = bytearray(0x50000 + 0x20000 + 0x20000)

    def put(at, data):
        image[at:at + len(data)] = data

    title = bytearray(0x440)
    title[0:6], title[0x18:0x1C], title[0x20:0x2E] = b"RMCP01", b"\x5D\x1C\x9E\xA3", b"MARIO KART WII"
    put(0, title[:0x80])
    put(0x60, b"\1\1")  # neither check sums nor encryption
    put(0x40000, struct.pack(">2I", 1, 0x40020 >> 2))  # one partition
    put(0x40020, struct.pack(">2I", 0x50000 >> 2, 0))  # here, of the kind "game"
    put(0x4E000, struct.pack(">I", 2))  # Europe
    put(0x4FFFC, b"\xC3\xF8\x1A\x8E")

    base, data = 0x50000, 0x70000
    name = bytes.fromhex("00010000524D4350")
    ticket = bytearray(0x2A4)
    ticket[0:4], ticket[0x140:0x15A], ticket[0x1DC:0x1E4] = b"\0\1\0\1", b"Root-CA00000001-XS00000003", name
    info = bytearray(0x1E4 + 0x24)
    info[0:4], info[0x140:0x15A], info[0x184:0x18C], info[0x18C:0x194] = b"\0\1\0\1", b"Root-CA00000001-CP00000004", bytes.fromhex("0000000100000024"), name
    info[0x194:0x19A], info[0x19C:0x19E], info[0x1DE:0x1E0] = b"\0\0\0\1RM", b"\0\2", b"\0\1"
    info[0x1E4:0x1F4] = struct.pack(">IHHQ", 0, 0, 1, 0x20000)
    put(base, ticket)
    put(base + 0x2A4, struct.pack(">6I", len(info), 0x2C0 >> 2, 0, 0x4E0 >> 2, 0x8000 >> 2, 0x20000 >> 2))
    put(base + 0x2BC, struct.pack(">I", 0x20000 >> 2))
    put(base + 0x2C0, info)

    main, files = 0x8000, 0x18000
    listing = struct.pack(">3I", 0x01000000, 0, 2) + struct.pack(">3I", 0, files + 0x100 >> 2, 6) + b"hello.txt\0"
    struct.pack_into(">4I", title, 0x420, main >> 2, files >> 2, len(listing) + 3 >> 2, len(listing) + 3 >> 2)
    put(data, title)
    put(data + 0x2440, loader())
    put(data + main, program())
    put(data + files, listing)
    put(data + files + 0x100, b"hello\n")
    return bytes(image)


if __name__ == "__main__":  # tourgame.py <disc file to make> [<the pack's picture to make>]
    import sys

    with open(sys.argv[1], "wb") as out:
        out.write(disc())
    if len(sys.argv) > 2:
        with open(sys.argv[2], "wb") as out:
            out.write(picture(GREEN, "LUMINOUS", "BETA 1"))
