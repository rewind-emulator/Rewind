"""Builds test-assets/roms/video-test.z64, a tiny original N64 program.

The N64's graphics chip (RDP) draws: blue, a red top-left quarter and a green bottom-right quarter.
It redraws forever. The console starts the ROM's boot area directly, so no Nintendo code is involved.
"""
import pathlib
import struct

R = dict(zero=0, t0=8, t1=9, t5=13, t6=14)


def i(op, rs, rt, imm):
    return (op << 26) | (R[rs] << 21) | (R[rt] << 16) | (imm & 0xFFFF)


def load(reg, value):
    return [i(15, "zero", reg, value >> 16), i(13, reg, reg, value)]


def store(value, base, offset):
    return load("t5", value) + [i(43, base, "t5", offset)]


def rect(color, x0, y0, x1, y1):
    return [(0xE7000000, 0), (0xF7000000, color << 16 | color),
            (0xF6000000 | x1 << 14 | y1 << 2, x0 << 14 | y0 << 2), ]


FRAMEBUFFER, LIST = 0x00100000, 0x00200000
commands = [
    (0xFF10013F, FRAMEBUFFER),          # colour image: 16-bit, 320 wide
    (0xED000000, 320 << 14 | 240 << 2),  # scissor
    (0xEF300000, 0),                    # fill mode
    *rect(0x003F, 0, 0, 319, 239),
    *rect(0xF801, 0, 0, 159, 119),
    *rect(0x07C1, 160, 120, 319, 239),
    (0xE9000000, 0),                    # full sync
]

code = load("t0", 0xA0000000 | LIST)
for n, word in enumerate(w for command in commands for w in command):
    code += store(word, "t0", n * 4)

code += load("t6", 0xA4400000)  # video interface
for offset, value in [(4, FRAMEBUFFER), (8, 320), (12, 0x200), (0x14, 0x03E52239), (0x18, 0x20D), (0x1C, 0xC15),
                      (0x20, 0x0C150C15), (0x24, 0x006C02EC), (0x28, 0x002501FF), (0x2C, 0x000E0204),
                      (0x30, 0x200), (0x34, 0x400), (0, 0x320E)]:
    code += store(value, "t6", offset)

code += load("t0", 0xA4100000)  # RDP command registers
loop = len(code)
code += store(LIST, "t0", 0) + store(LIST + len(commands) * 8, "t0", 4)
code += load("t1", 100000)
code += [i(9, "t1", "t1", -1), i(5, "t1", "zero", -2), 0]  # wait a little
code += [i(4, "zero", "zero", loop - (len(code) + 1)), 0]

rom = bytearray(2 * 1024 * 1024)
struct.pack_into(">IIII", rom, 0, 0x80371240, 0x0F, 0x80000400, 0x1444)
rom[0x20:0x34] = b"REWIND VIDEO TEST   "
rom[0x3B:0x3F] = b"NXXE"
assert 0x40 + len(code) * 4 <= 0x1000
struct.pack_into(">%dI" % len(code), rom, 0x40, *code)

target = pathlib.Path(__file__).resolve().parents[2] / "test-assets" / "roms" / "video-test.z64"
target.write_bytes(rom)
print("written", target.name, len(code), "instructions")
