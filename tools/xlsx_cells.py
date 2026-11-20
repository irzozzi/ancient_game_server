"""Минимальное чтение XLSX без сторонних библиотек (только zipfile + xml)."""
import re
import zipfile
import xml.etree.ElementTree as ET

NS = {"m": "http://schemas.openxmlformats.org/spreadsheetml/2006/main",
      "r": "http://schemas.openxmlformats.org/officeDocument/2006/relationships",
      "rel": "http://schemas.openxmlformats.org/package/2006/relationships"}


def col_to_idx(cell_ref):
    letters = re.match(r"([A-Z]+)", cell_ref).group(1)
    n = 0
    for ch in letters:
        n = n * 26 + (ord(ch) - 64)
    return n


def idx_to_col(n):
    s = ""
    while n:
        n, r = divmod(n - 1, 26)
        s = chr(65 + r) + s
    return s


class Book:
    def __init__(self, path):
        self.path = path
        self.z = zipfile.ZipFile(path)
        self.shared = []
        if "xl/sharedStrings.xml" in self.z.namelist():
            root = ET.fromstring(self.z.read("xl/sharedStrings.xml"))
            for si in root.findall("m:si", NS):
                self.shared.append("".join(t.text or "" for t in si.iter(
                    "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t")))
        wb = ET.fromstring(self.z.read("xl/workbook.xml"))
        rels = ET.fromstring(self.z.read("xl/_rels/workbook.xml.rels"))
        rel_map = {r.get("Id"): r.get("Target") for r in rels.findall("rel:Relationship", NS)}
        self.sheets = {}
        for sh in wb.find("m:sheets", NS).findall("m:sheet", NS):
            target = rel_map[sh.get("{http://schemas.openxmlformats.org/officeDocument/2006/relationships}id")]
            target = target.lstrip("/")
            if not target.startswith("xl/"):
                target = "xl/" + target
            self.sheets[sh.get("name")] = target
        self._cache = {}

    def sheet(self, name):
        """dict[(row, col)] -> value (str|float)."""
        if name in self._cache:
            return self._cache[name]
        root = ET.fromstring(self.z.read(self.sheets[name]))
        cells = {}
        for c in root.iter("{http://schemas.openxmlformats.org/spreadsheetml/2006/main}c"):
            ref = c.get("r")
            if not ref:
                continue
            row = int(re.match(r"[A-Z]+(\d+)", ref).group(1))
            col = col_to_idx(ref)
            t = c.get("t")
            v = c.find("m:v", NS)
            if t == "s":
                val = self.shared[int(v.text)] if v is not None else ""
                val = val.strip()
            elif t == "inlineStr":
                val = "".join(x.text or "" for x in c.iter(
                    "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}t")).strip()
            elif t == "str":
                val = v.text if v is not None else ""
            else:
                try:
                    val = float(v.text) if v is not None else None
                except (TypeError, ValueError):
                    val = v.text if v is not None else None
            if val is not None and val != "":
                cells[(row, col)] = val
        self._cache[name] = cells
        return cells

    def value(self, name, a1):
        m = re.match(r"([A-Z]+)(\d+)", a1)
        return self.sheet(name).get((int(m.group(2)), col_to_idx(m.group(1))))
