"""Generate an IDC script for IDA Free 9.5 from Il2CppDumper output.

The logic matches ida_with_struct_py3.py: import il2cpp.h, create functions
from Addresses, then name and type ScriptMethod, ScriptString, ScriptMetadata,
and ScriptMetadataMethod. IDA Free cannot run the Python version.
"""

import argparse
import json
import os

CHUNK_LINES = 3000


def idc_string(text):
    if text is None:
        text = ""
    parts = []
    piece = []

    def flush():
        if piece:
            parts.append('"' + "".join(piece) + '"')
            piece.clear()

    for ch in text:
        code = ord(ch)
        if ch == "\\":
            piece.append("\\\\")
        elif ch == '"':
            piece.append('\\"')
        elif ch == "\n":
            piece.append("\\n")
        elif ch == "\r":
            piece.append("\\r")
        elif ch == "\t":
            piece.append("\\t")
        elif 32 <= code < 127:
            piece.append(ch)
        else:
            data = ch.encode("utf-8")
            for byte in data:
                flush()
                parts.append('"\\x%02X"' % byte)
    flush()
    return " ".join(parts) if parts else '""'


class IdcWriter:
    def __init__(self, handle):
        self.handle = handle
        self.chunk_index = 0
        self.pending = []
        self.chunk_names = []

    def add(self, line):
        self.pending.append(line)
        if len(self.pending) >= CHUNK_LINES:
            self.flush()

    def flush(self):
        if not self.pending:
            return
        name = "chunk_%d" % self.chunk_index
        self.chunk_names.append(name)
        self.handle.write("static %s() {\n" % name)
        self.handle.write("  msg(\"%s\\n\");\n" % name)
        for line in self.pending:
            self.handle.write("  %s\n" % line)
        self.handle.write("}\n\n")
        self.pending = []
        self.chunk_index += 1


def main():
    game = r"C:\Program Files (x86)\Steam\steamapps\common\9 Kings"
    parser = argparse.ArgumentParser(description="Generate IDA Free IDC from Il2CppDumper files.")
    parser.add_argument("--script", default=os.path.join(game, "script.json"))
    parser.add_argument("--header", default=os.path.join(game, "il2cpp.h"))
    parser.add_argument("--out", default=os.path.join(game, "ida_with_struct.idc"))
    parser.add_argument(
        "--max-rva",
        type=lambda text: int(text, 0),
        default=0x5000000,
        help="Skip Addresses at or above this RVA. script.json ends with values past the image.",
    )
    args = parser.parse_args()

    with open(args.script, "r", encoding="utf-8") as handle:
        data = json.load(handle)

    header = args.header.replace("\\", "/")
    with open(args.out, "w", encoding="ascii", newline="\n") as out:
        out.write("#include <idc.idc>\n\n")
        out.write("/* Generated from script.json and il2cpp.h for IDA Free 9.5.\n")
        out.write("   Open GameAssembly.dll, then File > Script file and choose this IDC. */\n\n")
        out.write("static get_addr(ea) {\n")
        out.write("  return get_imagebase() + ea;\n")
        out.write("}\n\n")
        out.write("static set_name_ex(ea, name) {\n")
        out.write("  if (set_name(ea, name, SN_NOWARN | SN_NOCHECK) == 0)\n")
        out.write("    set_name(ea, form(\"%s_%a\", name, ea), SN_NOWARN | SN_NOCHECK);\n")
        out.write("}\n\n")
        out.write("static make_function(start, end) {\n")
        out.write("  auto next_func;\n")
        out.write("  next_func = get_next_func(start);\n")
        out.write("  if (next_func != BADADDR && next_func < end)\n")
        out.write("    end = next_func;\n")
        out.write("  if (get_func_attr(start, FUNCATTR_START) == start)\n")
        out.write("    del_func(start);\n")
        out.write("  add_func(start, end);\n")
        out.write("}\n\n")
        out.write("static apply_sig(ea, sig) {\n")
        out.write("  auto t;\n")
        out.write("  t = parse_decl(sig, 0);\n")
        out.write("  if (t == 0)\n")
        out.write("    return;\n")
        out.write("  apply_type(ea, t, TINFO_DEFINITE);\n")
        out.write("}\n\n")

        writer = IdcWriter(out)
        addresses = data.get("Addresses") or []
        usable = [addr for addr in addresses if isinstance(addr, int) and 0 <= addr < args.max_rva]
        skipped = len(addresses) - len(usable)
        for index in range(len(usable) - 1):
            writer.add("make_function(get_addr(%d), get_addr(%d));" % (usable[index], usable[index + 1]))

        for method in data.get("ScriptMethod") or []:
            addr = method.get("Address")
            name = method.get("Name") or ""
            if not isinstance(addr, int) or not name:
                continue
            writer.add("set_name_ex(get_addr(%d), %s);" % (addr, idc_string(name)))
            signature = method.get("Signature")
            if signature:
                writer.add("apply_sig(get_addr(%d), %s);" % (addr, idc_string(signature)))

        for index, item in enumerate(data.get("ScriptString") or [], start=1):
            addr = item.get("Address")
            if not isinstance(addr, int):
                continue
            writer.add("set_name(get_addr(%d), \"StringLiteral_%d\", SN_NOWARN);" % (addr, index))
            writer.add("set_cmt(get_addr(%d), %s, 1);" % (addr, idc_string(item.get("Value") or "")))

        for item in data.get("ScriptMetadata") or []:
            addr = item.get("Address")
            name = item.get("Name") or ""
            if not isinstance(addr, int) or not name:
                continue
            writer.add("set_name_ex(get_addr(%d), %s);" % (addr, idc_string(name)))
            writer.add("set_cmt(get_addr(%d), %s, 1);" % (addr, idc_string(name)))
            signature = item.get("Signature")
            if signature:
                writer.add("apply_sig(get_addr(%d), %s);" % (addr, idc_string(signature)))

        for item in data.get("ScriptMetadataMethod") or []:
            addr = item.get("Address")
            name = item.get("Name") or ""
            method_addr = item.get("MethodAddress")
            if not isinstance(addr, int) or not isinstance(method_addr, int) or not name:
                continue
            writer.add("set_name_ex(get_addr(%d), %s);" % (addr, idc_string(name)))
            writer.add("set_cmt(get_addr(%d), %s, 1);" % (addr, idc_string(name)))
            writer.add("set_cmt(get_addr(%d), form(\"%%X\", get_addr(%d)), 0);" % (addr, method_addr))

        writer.flush()

        out.write("static main() {\n")
        out.write("  msg(\"parsing il2cpp.h\\n\");\n")
        out.write("  parse_decls(%s, PT_FILE | PT_REPLACE);\n" % idc_string(header))
        for name in writer.chunk_names:
            out.write("  %s();\n" % name)
        out.write("  msg(\"Script finished!\\n\");\n")
        out.write("}\n")

    print("Wrote %s" % args.out)
    print("Chunks: %d" % len(writer.chunk_names))
    print("Address entries used: %d, skipped: %d" % (len(usable), skipped))


if __name__ == "__main__":
    main()
