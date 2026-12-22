#!/usr/bin/env python
# -*- coding: utf-8 -*-
"""生成中文 CustomSettingNames.xml（程序目录可直接覆盖的元数据文件）。

合并策略（重要，别乱改，会改行为）：
  * 以程序内嵌的默认 CSN 为基准 —— 字段、取值、Hidden、OverrideDefault 全量照抄；
  * 只从 Reference.xml 补两样东西：CSN 没覆盖到的设置项（新增条目），
    以及 CSN 条目里为空的 名称/说明/分组;
  * 绝不把 Reference.xml 的 Hidden / OverrideDefault / Min|MaxRequiredDriverVersion /
    FallbackType / 取值名 搬进来 —— 否则会改变设置可见性、默认值和第二列显示长度。
"""
import json
import os
import re
import sys
import time
import urllib.parse
import urllib.request

from lxml import etree

TOOLS = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(TOOLS)

# 默认路径按仓库内自洽；都可以用命令行覆盖
CSN_EMBED = os.path.join(REPO, "work", "csn_embed.xml")
REFERENCE = ""
CACHE = os.path.join(REPO, "data", "csn_cache.json")
OUT = os.path.join(REPO, "data", "CustomSettingNames.zh.xml")

USAGE = """用法:
  python translate_csn.py --reference <Reference.xml> [选项]

必填:
  --reference <path>   NVIDIA Profile Inspector 目录里的 Reference.xml

可选:
  --csn <path>         程序内嵌的默认 CSN（用 tools/Extract-Csn.ps1 从 exe 导出）
                       默认: work/csn_embed.xml
  --cache <path>       翻译缓存，可复用；重复运行只翻新增字符串
                       默认: data/csn_cache.json
  --out <path>         输出文件
                       默认: data/CustomSettingNames.zh.xml
  -h, --help           显示本帮助
"""


def parse_args(argv):
    cfg = {"csn": CSN_EMBED, "reference": REFERENCE, "cache": CACHE, "out": OUT}
    i = 1
    while i < len(argv):
        key = argv[i]
        if key in ("-h", "--help"):
            print(USAGE)
            raise SystemExit(0)
        if key in ("--csn", "--reference", "--cache", "--out"):
            if i + 1 >= len(argv):
                print(USAGE)
                raise SystemExit(2)
            cfg[key[2:]] = argv[i + 1]
            i += 2
            continue
        i += 1
    return cfg

BATCH = 24
SLEEP = 0.10
SENTINEL = "\n@@@\n"
URL = "https://translate.googleapis.com/translate_a/single"

GLOSSARY = [
    ("垫片", "Shim"),
    ("垫片层", "Shim 层"),
    ("匀场层", "Shim 层"),
    ("LOD 偏置", "LOD 偏移"),
    ("LOD偏置", "LOD 偏移"),
    ("负 LOD 偏置", "负 LOD 偏移"),
    ("各向异性的", "各向异性"),
    ("驱动程序", "驱动"),
    ("立体声", "立体"),
    ("立体声的", "立体"),
    ("残疾人", "禁用"),
    ("残障", "禁用"),
    ("升级和帧生成", "放大和帧生成"),
    ("同步和刷新", "同步与刷新"),
    ("抗锯齿和锐化", "抗锯齿与锐化"),
    ("系统、内存和计算", "系统、内存与计算"),
    ("SLI 和 NVLINK", "SLI 与 NVLink"),
    ("未知的驱动设置", "未知驱动设置"),
    ("渲染功能", "渲染特性"),
    ("纹理过滤功能", "纹理过滤"),
]

TEXT_FIELDS = ("UserfriendlyName", "Description", "GroupName")
ALL_FIELDS = ("UserfriendlyName", "Description", "GroupName", "AlternateNames",
              "OverrideDefault", "MinRequiredDriverVersion", "MaxRequiredDriverVersion",
              "Hidden", "HasConstraints", "FallbackType", "DataType")


def load_embed(path):
    tree = etree.parse(path)
    out = {}
    for cs in tree.iter("CustomSetting"):
        hexid = (cs.findtext("HexSettingID") or "").strip()
        if not hexid:
            continue
        rec = {"HexSettingID": hexid, "values": {}}
        for f in ALL_FIELDS:
            rec[f] = (cs.findtext(f) or "").strip()
        vals = cs.find("SettingValues")
        if vals is not None:
            for v in vals.iter("CustomSettingValue"):
                hv = (v.findtext("HexValue") or "").strip()
                nm = (v.findtext("UserfriendlyName") or "").strip()
                if hv:
                    rec["values"][hv.upper()] = nm
        out[hexid.upper()] = rec
    return out


def load_ref(path):
    tree = etree.parse(path)
    out = {}
    for cs in tree.iter("CustomSetting"):
        hexid = (cs.findtext("HexSettingID") or "").strip()
        if not hexid:
            continue
        out[hexid.upper()] = {
            "HexSettingID": hexid,
            "UserfriendlyName": (cs.findtext("UserfriendlyName") or "").strip(),
            "Description": (cs.findtext("Description") or "").strip(),
            "GroupName": (cs.findtext("GroupName") or "").strip(),
        }
    return out


def join(emb, ref):
    merged = {}
    for key, rec in emb.items():
        merged[key] = rec
        r = ref.get(key)
        if r:
            for f in TEXT_FIELDS:
                if not merged[key].get(f) and r.get(f):
                    merged[key][f] = r[f]
    added = 0
    for key, r in ref.items():
        if key in merged:
            continue
        rec = {f: "" for f in ALL_FIELDS}
        rec.update({"HexSettingID": r["HexSettingID"],
                    "UserfriendlyName": r["UserfriendlyName"],
                    "Description": r["Description"],
                    "GroupName": r["GroupName"],
                    "values": {},
                    "from_ref": True})
        merged[key] = rec
        added += 1
    return merged, added


def translatable(s):
    if not s or len(s) > 1200:
        return False
    if "@@@" in s or "\n" in s or "\r" in s:
        return False
    if re.fullmatch(r"0x[0-9A-Fa-f]+", s):
        return False
    if re.fullmatch(r"[\d\s\.\,\-\+/:%]+", s):
        return False
    if re.fullmatch(r"\d+\s*FPS", s, re.I):   # 120 FPS 这种别翻
        return False
    if not re.search(r"[A-Za-z]{2}", s):
        return False
    return True


def name_translatable(s):
    """设置名只翻“多个单词”的：驱动内部标识（Rhwequalatscreen / Vsh2 / Stereoorthoenable
    这种单 token 驼峰）机翻会变成音译垃圾，保持英文反而更可读。"""
    # 实测机翻名称质量不稳（"BM 提供回收 Dx1x"、"开普勒应用 ALD 战争"），
    # 名称一律保留原文，交给启动器的词典翻译常用项；说明/分组才走机翻。
    return False


def post(t):
    t = t.strip()
    for bad, good in GLOSSARY:
        t = t.replace(bad, good)
    return t


def request_batch(items):
    q = SENTINEL.join(items)
    url = URL + "?client=gtx&sl=en&tl=zh-CN&dt=t&q=" + urllib.parse.quote(q, safe="")
    req = urllib.request.Request(url, headers={"User-Agent": "Mozilla/5.0"})
    with urllib.request.urlopen(req, timeout=30) as r:
        data = json.loads(r.read().decode("utf-8", "replace"))
    raw = "".join(c[0] for c in data[0] if c and c[0])
    return [seg.strip() for seg in raw.split("@@@")]


def save_cache(cache):
    tmp = CACHE + ".tmp"
    with open(tmp, "w", encoding="utf-8") as f:
        json.dump(cache, f, ensure_ascii=False)
    os.replace(tmp, CACHE)


def main(cfg):
    global CSN_EMBED, REFERENCE, CACHE, OUT
    CSN_EMBED = cfg["csn"]
    REFERENCE = cfg["reference"]
    CACHE = cfg["cache"]
    OUT = cfg["out"]

    if not REFERENCE or not os.path.exists(REFERENCE):
        print(USAGE)
        print("错误: --reference 指向的 Reference.xml 不存在")
        raise SystemExit(2)
    if not os.path.exists(CSN_EMBED):
        print(USAGE)
        print("错误: 找不到内嵌 CSN: " + CSN_EMBED)
        print("      用 tools/Extract-Csn.ps1 从 nvidiaProfileInspector.exe 里导出")
        raise SystemExit(2)
    out_dir = os.path.dirname(OUT)
    if out_dir:
        os.makedirs(out_dir, exist_ok=True)

    emb = load_embed(CSN_EMBED)
    ref = load_ref(REFERENCE)
    merged, added = join(emb, ref)
    print("内嵌 %d 项 / Reference %d 项 / 合并 %d 项（新增 %d）"
          % (len(emb), len(ref), len(merged), added), flush=True)

    uniq = set()
    for rec in merged.values():
        if name_translatable(rec.get("UserfriendlyName")):
            uniq.add(rec["UserfriendlyName"])
        for f in ("Description", "GroupName"):
            if translatable(rec.get(f)):
                uniq.add(rec[f])
        for nm in rec["values"].values():
            if translatable(nm):
                uniq.add(nm)
    todo_all = sorted(uniq)
    print("待翻译字符串 %d 条" % len(todo_all), flush=True)

    cache = {}
    if os.path.exists(CACHE):
        try:
            with open(CACHE, encoding="utf-8") as f:
                cache = json.load(f)
            print("缓存可用 %d 条" % len(cache), flush=True)
        except Exception:
            cache = {}
            print("缓存损坏，重新开始", flush=True)

    todo = [s for s in todo_all if s not in cache]
    print("还需翻译 %d 条" % len(todo), flush=True)
    done = 0
    i = 0
    t0 = time.time()
    while i < len(todo):
        batch = todo[i:i + BATCH]
        try:
            outs = request_batch(batch)
        except Exception as e:
            print("  批失败(%s)，单条重试" % e, flush=True)
            outs = []
        if len(outs) != len(batch):
            outs = []
            for one in batch:
                try:
                    r = request_batch([one])
                    outs.append(r[0] if r else one)
                except Exception:
                    outs.append(one)
                time.sleep(0.10)
        for src, dst in zip(batch, outs):
            cache[src] = post(dst) if dst else src
        i += BATCH
        done += len(batch)
        if (i // BATCH) % 10 == 0:
            save_cache(cache)
            rate = done / max(1e-6, time.time() - t0)
            print("  %d/%d  %.1f 条/秒" % (done, len(todo), rate), flush=True)
        time.sleep(SLEEP)
    save_cache(cache)

    def tr(s):
        return post(cache.get(s, s))

    def tr_name(s):
        return post(cache.get(s, s)) if name_translatable(s) else s

    root = etree.Element("CustomSettingNames")
    settings_el = etree.SubElement(root, "Settings")
    for key in sorted(merged):
        rec = merged[key]
        cs = etree.SubElement(settings_el, "CustomSetting")
        etree.SubElement(cs, "UserfriendlyName").text = tr_name(rec["UserfriendlyName"]) or rec["HexSettingID"]
        etree.SubElement(cs, "HexSettingID").text = rec["HexSettingID"]
        if rec["Description"]:
            etree.SubElement(cs, "Description").text = tr(rec["Description"])
        if rec["GroupName"]:
            etree.SubElement(cs, "GroupName").text = tr(rec["GroupName"])
        if rec.get("AlternateNames"):
            etree.SubElement(cs, "AlternateNames").text = rec["AlternateNames"]
        if rec.get("OverrideDefault"):
            etree.SubElement(cs, "OverrideDefault").text = rec["OverrideDefault"]
        if rec.get("MinRequiredDriverVersion"):
            etree.SubElement(cs, "MinRequiredDriverVersion").text = rec["MinRequiredDriverVersion"]
        if rec.get("MaxRequiredDriverVersion"):
            etree.SubElement(cs, "MaxRequiredDriverVersion").text = rec["MaxRequiredDriverVersion"]
        if rec.get("Hidden"):
            etree.SubElement(cs, "Hidden").text = rec["Hidden"]
        if rec.get("HasConstraints"):
            etree.SubElement(cs, "HasConstraints").text = rec["HasConstraints"]
        if rec.get("FallbackType"):
            etree.SubElement(cs, "FallbackType").text = rec["FallbackType"]
        if rec["values"]:
            sv = etree.SubElement(cs, "SettingValues")
            for hv in sorted(rec["values"]):
                nm = rec["values"][hv]
                v = etree.SubElement(sv, "CustomSettingValue")
                etree.SubElement(v, "UserfriendlyName").text = tr(nm) if nm else hv
                etree.SubElement(v, "HexValue").text = hv

    etree.ElementTree(root).write(OUT, encoding="utf-8", xml_declaration=True, pretty_print=True)
    print("写出 %s (%d 字节)" % (OUT, os.path.getsize(OUT)), flush=True)


if __name__ == "__main__":
    main(parse_args(sys.argv))
