#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
机械黎明 (Mechanical Dawn) 全量物品 / 配方 / 科技表源码驱动导出与完整性自检脚本（v0.18.2+）

零第三方依赖，仅使用 Python 3.12 标准库。
只读读取：
  - 原版基线：C:\\XCM\\DSP MOD\\tools\\{items_raw.json, recipes_raw.json, techs_raw.json}
  - 本 MOD 源码：Data/、Core/、Features/ 下全部原型定义与运行期后置变更

输出（至 docs/）：
  - 机械黎明-物品表-0.18.2.md / .csv
  - 机械黎明-配方表-0.18.2.md / .csv
  - 机械黎明-科技表-0.18.2.md / .csv
  - 机械黎明-配方科技总表-v0.18.2.xlsx（5 页签：说明 / 物品总表 / 配方总表 / 科技总表 / 阶段隔断与页签汇总）

用法：
  C:\\AI\\Python312\\python.exe tools\\export_catalog.py
  C:\\AI\\Python312\\python.exe tools\\export_catalog.py --verify
"""

import argparse
import collections
import csv
import datetime
import json
import pathlib
import re
import sys
import zipfile
from xml.sax.saxutils import escape as xml_escape

MOD_VERSION = "0.19.0"
ROOT = pathlib.Path(__file__).resolve().parent.parent
VANILLA_DIR = pathlib.Path(r"C:\XCM\DSP MOD\tools")
DOCS_DIR = ROOT / "docs"

# ────────────────────────────── C# 解析辅助 ──────────────────────────────

def read_text(rel: str) -> str:
    return (ROOT / rel).read_text(encoding="utf-8")


def strip_line_comments(code: str) -> str:
    out = []
    for line in code.splitlines():
        in_str = False
        i = 0
        cut = len(line)
        while i < len(line):
            c = line[i]
            if c == '"' and (i == 0 or line[i - 1] != "\\"):
                in_str = not in_str
            elif not in_str and c == "/" and i + 1 < len(line) and line[i + 1] == "/":
                cut = i
                break
            i += 1
        out.append(line[:cut])
    return "\n".join(out)


def parse_struct_blocks(code: str, struct_name: str) -> list[str]:
    blocks = []
    pat = re.compile(r"new\s+" + re.escape(struct_name) + r"\s*\{")
    pos = 0
    while True:
        m = pat.search(code, pos)
        if not m:
            break
        start = m.end()
        depth = 1
        i = start
        in_str = False
        while i < len(code) and depth > 0:
            c = code[i]
            if c == '"' and (i == 0 or code[i - 1] != "\\"):
                in_str = not in_str
            elif not in_str:
                if c == "{":
                    depth += 1
                elif c == "}":
                    depth -= 1
            i += 1
        blocks.append(code[start : i - 1])
        pos = i
    return blocks


def get_int(blk: str, field: str, default: int = 0) -> int:
    m = re.search(r"\b" + re.escape(field) + r"\s*=\s*(-?\d+)L?", blk)
    return int(m.group(1)) if m else default


def get_float(blk: str, field: str, default: float = 0.0) -> float:
    m = re.search(r"\b" + re.escape(field) + r"\s*=\s*(-?[\d.]+)f?", blk)
    return float(m.group(1)) if m else default


def get_bool(blk: str, field: str, default: bool = False) -> bool:
    m = re.search(r"\b" + re.escape(field) + r"\s*=\s*(true|false)", blk)
    return (m.group(1) == "true") if m else default


def get_str(blk: str, field: str, default: str = "") -> str:
    m = re.search(r'\b' + re.escape(field) + r'\s*=\s*"((?:[^"\\]|\\.)*)"', blk)
    if not m:
        return default
    raw = m.group(1)
    return raw.replace(r"\"", '"').replace(r"\n", "\n").replace(r"\t", "\t").replace(r"\\", "\\")


def get_int_array(blk: str, field: str) -> list[int]:
    m = re.search(r"\b" + re.escape(field) + r"\s*=\s*new\s+int\[\d*\]\s*\{([^}]*)\}", blk)
    if not m or not m.group(1).strip():
        return []
    return [int(x.strip()) for x in m.group(1).split(",") if x.strip()]


def parse_grid_entries(code: str, array_name: str) -> dict[int, tuple[int, int]]:
    m = re.search(rf"{re.escape(array_name)}\s*=\s*new\s+GridEntry\[\]\s*\{{(.*?)\}};", code, re.S)
    if not m:
        raise RuntimeError(f"找不到 GridEntry 数组 {array_name}")
    res = {}
    for gm in re.finditer(r"new\s+GridEntry\s*\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)", m.group(1)):
        res[int(gm.group(1))] = (int(gm.group(2)), int(gm.group(3)))
    return res


def stage_of_x(x: float) -> str:
    if x < 29:
        return "S1"
    if x < 49:
        return "S2"
    if x < 69:
        return "S3"
    if x < 81:
        return "S4"
    if x < 101:
        return "S5"
    if x < 121:
        return "S6"
    return "S7"


def stage_label(st: str) -> str:
    return {
        "S1": "S1（电磁矩阵）",
        "S2": "S2（能量矩阵）",
        "S3": "S3（结构矩阵）",
        "S4": "S4（化工矩阵）",
        "S5": "S5（信息矩阵）",
        "S6": "S6（引力矩阵）",
        "S7": "S7（宇宙矩阵）",
        "UPG": "升级页",
    }.get(st, st)


RECIPE_TYPE_NAMES = {
    0: "无",
    1: "冶炼 (Smelt)",
    2: "化工 (Chemical)",
    3: "精炼 (Refine)",
    4: "制造 (Assemble)",
    5: "对撞 (Particle)",
    6: "能量枢纽 (Exchange)",
    7: "光子 (PhotonStore)",
    8: "分馏 (Fractionate)",
    15: "研究 (Research)",
    20: "元素熔炉专属 (20→26)",
    21: "物质重组炉 (21)",
    27: "超导对撞机专属 (27)",
}

RECIPE_FACILITY_NAMES = {
    1: "电弧/位面/负熵熔炉（兼容元素熔炉）",
    2: "化工厂 / 量子化工厂",
    3: "精炼厂",
    4: "制造台 Mk.I~IV",
    5: "微型粒子对撞机 / 超导粒子对撞机 Mk.II",
    6: "能量枢纽",
    7: "射线接收站",
    8: "分馏塔",
    15: "矩阵研究站 / 自演化研究站",
    20: "元素熔炉 (2713)",
    27: "超导粒子对撞机 Mk.II (2717)",
}

PLACEMENT_LABEL = {
    "Items": "物品页 (Vanilla 1)",
    "Buildings": "建筑页 (Vanilla 2)",
    "Smelt": "熔炼页 (MOD)",
    "Chemical": "化工页 (MOD)",
    "None": "停用/未落格",
}

BUILD_CAT_NAMES = {
    1: "电力",
    2: "采集",
    5: "生产",
    8: "戴森球",
}

MATRIX_NAMES = {
    6001: "电磁矩阵",
    6002: "能量矩阵",
    6003: "结构矩阵",
    6011: "化工矩阵",
    6004: "信息矩阵",
    6005: "引力矩阵",
    6006: "宇宙矩阵",
    6007: "分子装配枢纽",
}

# ────────────────────────────── 数据加载与运行期叠加 ──────────────────────────────

def load_all():
    v_items = {x["ID"]: x for x in json.loads((VANILLA_DIR / "items_raw.json").read_text(encoding="utf-8"))}
    v_recipes = {x["ID"]: x for x in json.loads((VANILLA_DIR / "recipes_raw.json").read_text(encoding="utf-8"))}
    v_techs = {x["ID"]: x for x in json.loads((VANILLA_DIR / "techs_raw.json").read_text(encoding="utf-8"))}

    # 1. 本地化文本
    text_entries = []
    txt_map: dict[str, tuple[str, str]] = {}
    gen_text_src = read_text("Data/GeneratedText.cs")
    entry_re = re.compile(
        r'new\s+TextDef\s*\{\s*Key\s*=\s*"([^"]+)"\s*,\s*En\s*=\s*"((?:[^"\\]|\\.)*)"\s*,\s*Cn\s*=\s*"((?:[^"\\]|\\.)*)"\s*\}'
    )
    for ln, line in enumerate(gen_text_src.splitlines(), 1):
        for m in entry_re.finditer(line):
            k = m.group(1)
            en = m.group(2).replace(r"\"", '"').replace(r"\n", "\n")
            cn = m.group(3).replace(r"\"", '"').replace(r"\n", "\n")
            text_entries.append((ln, k, en, cn))
            txt_map[k] = (cn, en)

    # 2. 原版物品改名/改描述/改来源
    van_renames = {}
    for blk in parse_struct_blocks(read_text("Data/GeneratedVanilla.cs"), "RenameDef"):
        iid = get_int(blk, "ItemId")
        van_renames[iid] = {
            "cn": get_str(blk, "Cn"),
            "en": get_str(blk, "En"),
            "descCn": get_str(blk, "DescCn"),
            "descEn": get_str(blk, "DescEn"),
            "sourceCn": get_str(blk, "SourceCn"),
            "sourceEn": get_str(blk, "SourceEn"),
            "clearFuel": get_bool(blk, "ClearFuel"),
        }

    # 3. MOD 物品与建筑
    gen_items_src = read_text("Data/GeneratedItems.cs")
    mod_materials = {}
    mod_buildings = {}
    mat_part, bld_part = gen_items_src.split("internal static readonly ItemDef[] Buildings", 1)
    for is_bld, part in ((False, mat_part), (True, bld_part)):
        for blk in parse_struct_blocks(part, "ItemDef"):
            iid = get_int(blk, "Id")
            nk = get_str(blk, "NameKey")
            dk = get_str(blk, "DescKey")
            rec = {
                "id": iid,
                "docId": get_int(blk, "DocId"),
                "nameKey": nk,
                "descKey": dk,
                "cn": txt_map.get(nk, (nk, ""))[0],
                "en": txt_map.get(nk, ("", nk))[1],
                "descCn": txt_map.get(dk, ("", ""))[0],
                "descEn": txt_map.get(dk, ("", ""))[1],
                "stack": get_int(blk, "Stack"),
                "fluid": get_bool(blk, "Fluid"),
                "row": get_int(blk, "Row"),
                "col": get_int(blk, "Index"),
                "isBuilding": is_bld,
                "modelId": get_int(blk, "ModelId"),
                "reuseModelId": get_int(blk, "ReuseModelId"),
                "srcItemId": get_int(blk, "SrcItemId"),
                "preTech": get_int(blk, "PreTech"),
            }
            if is_bld:
                mod_buildings[iid] = rec
            else:
                mod_materials[iid] = rec
    mod_items = {**mod_materials, **mod_buildings}

    # 4. 建造栏绑定 (Core/BuildBarPlacement.cs)
    build_bar = {}
    bb_src = strip_line_comments(read_text("Core/BuildBarPlacement.cs"))
    for m in re.finditer(r"new\s+Entry\s*\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)", bb_src):
        iid, cat, pref = int(m.group(1)), int(m.group(2)), int(m.group(3))
        if pref > 0:
            build_bar[iid] = f"{BUILD_CAT_NAMES.get(cat, str(cat))} (第1排 第{pref}格)"
        else:
            build_bar[iid] = f"{BUILD_CAT_NAMES.get(cat, str(cat))} (第2排 扩展)"

    # 5. GridLayoutAllocator 精确表
    gla_src = read_text("Core/GridLayoutAllocator.cs")
    gla_van_blds = parse_grid_entries(gla_src, "VanillaBuildings")
    gla_rec_items = parse_grid_entries(gla_src, "VanillaRecipeItems")
    gla_rec_blds = parse_grid_entries(gla_src, "VanillaRecipeBuildings")
    gla_rec_smelt = parse_grid_entries(gla_src, "VanillaRecipeSmelt")
    gla_rec_chem = parse_grid_entries(gla_src, "VanillaRecipeChemical")

    # 6. 自然矿脉与化工海洋
    natural_sources = {
        1000: "水（地中海/海洋行星）",
        1001: "磁铁矿脉（母星系及全星系）",
        1002: "单质铜脉〔珍奇〕（仅出生星地中海）",
        1003: "硅石矿脉（母星系熔岩/月球等；亦可由石灰岩选硅）",
        1004: "钛铁矿脉（跨星系；母星系禁生）",
        1005: "石灰岩脉（母星系及全星系）",
        1006: "烟煤矿脉（母星系及全星系）",
        1007: "原油涌泉（母星系地中海及全星系）",
        1011: "陨铁矿脉〔珍奇〕（仅出生星地中海，燃料属性已清零）",
        1012: "金伯利矿脉〔珍奇〕（仅出生星地中海）",
        1013: "分形硅石矿脉〔珍奇〕（仅出生星地中海）",
        1014: "光栅石矿脉〔珍奇〕（仅出生星地中海）",
        1015: "刺笋结晶矿脉〔珍奇〕（外星系）",
        1016: "单极磁石矿脉〔珍奇〕（仅出生星地中海）",
        1030: "木材（植被采集）",
        1031: "植物燃料（植被采集）",
        1116: "硫酸海洋（火山灰等外星系主题）",
        1120: "氢（气态巨星轨道采集）",
        1121: "重氢（气态巨星轨道采集）",
        6109: "苯海洋（OceanThemesFeature 外星系化工海洋）",
        6180: "黄铜矿脉（非出生星普通铜脉）",
        6201: "卤水海洋（OceanThemesFeature 外星系化工海洋）",
        6209: "石脑油海洋（OceanThemesFeature 外星系化工海洋）",
        6212: "岩浆海洋（熔岩星球 Theme 9）",
    }

    # 7. 配方合并（原版 + 静态编辑 + 运行期 67×10 + MOD 新配方 + 163 分子装配枢纽）
    gen_rec_src = read_text("Data/GeneratedRecipes.cs")
    new_recipes = {}
    for blk in parse_struct_blocks(gen_rec_src, "RecipeDef"):
        rid = get_int(blk, "Id")
        nk = get_str(blk, "NameKey")
        m_pl = re.search(r"\bPlacement\s*=\s*RecipePlacement\.(\w+)", blk)
        new_recipes[rid] = {
            "id": rid,
            "type": get_int(blk, "Type"),
            "customType": get_bool(blk, "CustomType"),
            "time": get_int(blk, "Time"),
            "in": get_int_array(blk, "In"),
            "inc": get_int_array(blk, "InCount"),
            "out": get_int_array(blk, "Out"),
            "outc": get_int_array(blk, "OutCount"),
            "tech": get_int(blk, "Tech"),
            "placement": m_pl.group(1) if m_pl else "None",
            "row": get_int(blk, "Row"),
            "col": get_int(blk, "Index"),
            "retired": get_bool(blk, "Retired"),
            "handcraft": get_bool(blk, "Handcraft"),
            "nameKey": nk,
            "cn": txt_map.get(nk, (nk, ""))[0],
            "en": txt_map.get(nk, ("", nk))[1],
            "descCn": txt_map.get(f"MechDawn_Recipe_{rid}_Desc", ("", ""))[0],
            "descEn": txt_map.get(f"MechDawn_Recipe_{rid}_Desc", ("", ""))[1],
        }

    edit_recipes = {}
    for blk in parse_struct_blocks(gen_rec_src, "RecipeEditDef"):
        rid = get_int(blk, "Id")
        edit_recipes[rid] = {
            "id": rid,
            "type": get_int(blk, "Type"),
            "time": get_int(blk, "Time"),
            "in": get_int_array(blk, "In"),
            "inc": get_int_array(blk, "InCount"),
            "out": get_int_array(blk, "Out"),
            "outc": get_int_array(blk, "OutCount"),
            "handcraft": get_bool(blk, "Handcraft"),
            "keepText": get_bool(blk, "KeepVanillaText"),
            "origName": get_str(blk, "OrigName"),
        }

    # Injector 常量
    inj_nc = strip_line_comments(read_text("Core/Injector.cs"))
    disabled_van = set(
        int(x) for x in re.findall(r"\d+", re.search(r"DisabledVanillaRecipes\s*=\s*new\s+int\[\]\s*\{([^}]+)\}", inj_nc).group(1))
    )
    retired_mod = set(
        int(x) for x in re.findall(r"\d+", re.search(r"RetiredModRecipes\s*=\s*new\s+int\[\]\s*\{([^}]+)\}", inj_nc).group(1))
    )
    nonprod_mod = set(
        int(x) for x in re.findall(r"\d+", re.search(r"NonProductiveRecipes\s*=\s*new\s+int\[\]\s*\{([^}]+)\}", inj_nc).group(1))
    )
    coil_rewire = set(
        int(x) for x in re.findall(r"\d+", re.search(r"CoilIndustryRecipes.*?\{([^}]+)\}", inj_nc, re.S).group(1))
    )

    # ElementFurnace 开局解锁专属配方
    ef_nc = strip_line_comments(read_text("Features/ElementFurnace/ElementFurnaceConsts.cs"))
    ef_exclusive = set(
        int(x) for x in re.findall(r"\d+", re.search(r"SpecExclusiveRecipeIds\s*=\s*\{([^}]+)\}", ef_nc).group(1))
    )

    # 合并完整配方字典
    recipes: dict[int, dict] = {}
    for rid, vr in v_recipes.items():
        if rid in gla_rec_items:
            pl, row, col = "Items", gla_rec_items[rid][0], gla_rec_items[rid][1]
        elif rid in gla_rec_blds:
            pl, row, col = "Buildings", gla_rec_blds[rid][0], gla_rec_blds[rid][1]
        elif rid in gla_rec_smelt:
            pl, row, col = "Smelt", gla_rec_smelt[rid][0], gla_rec_smelt[rid][1]
        elif rid in gla_rec_chem:
            pl, row, col = "Chemical", gla_rec_chem[rid][0], gla_rec_chem[rid][1]
        else:
            pl, row, col = "None", 0, 0
        recipes[rid] = {
            "id": rid,
            "source": "原版",
            "cn": vr["Name"],
            "en": vr["Name"],
            "descCn": vr.get("Description", ""),
            "type": vr["Type"],
            "time": vr["TimeSpend"],
            "in": list(vr["Items"]),
            "inc": list(vr["ItemCounts"]),
            "out": list(vr["Results"]),
            "outc": list(vr["ResultCounts"]),
            "handcraft": bool(vr["Handcraft"]),
            "nonProd": bool(vr["NonProductive"]),
            "enabled": rid not in disabled_van,
            "status": "停用（原版高效配方）" if rid in disabled_van else "启用",
            "placement": pl,
            "row": row,
            "col": col,
            "note": "",
        }

    for rid, er in edit_recipes.items():
        r = recipes[rid]
        r["in"] = list(er["in"])
        r["inc"] = list(er["inc"])
        if er["keepText"]:
            r["source"] = "原版（0.18.1 建筑输入调整）"
        else:
            r["source"] = "原版（MOD 改造）"
            if er["type"] > 0:
                r["type"] = er["type"]
            if er["time"] > 0:
                r["time"] = er["time"]
            if er["out"]:
                r["out"] = list(er["out"])
                r["outc"] = list(er["outc"])
            r["handcraft"] = er["handcraft"]
            nk = f"MechDawn_Recipe_Edit_{rid}_Name"
            dk = f"MechDawn_Recipe_Edit_{rid}_Desc"
            if nk in txt_map:
                r["cn"], r["en"] = txt_map[nk]
            if dk in txt_map:
                r["descCn"] = txt_map[dk][0]

    # PowerGridAndSolarFeature 运行期配方 67（太阳能板）原料 ×10
    if 67 in recipes:
        recipes[67]["inc"] = [c * 10 for c in recipes[67]["inc"]]
        recipes[67]["source"] = "原版（运行期 67×10）"
        recipes[67]["note"] = "PowerGridAndSolarFeature 在加载完成后将全部原料数量 ×10"

    for rid, nr in new_recipes.items():
        enabled = not (nr["retired"] or rid in retired_mod)
        recipes[rid] = {
            "id": rid,
            "source": "MOD 新增",
            "cn": nr["cn"],
            "en": nr["en"],
            "descCn": nr["descCn"],
            "type": nr["type"],
            "time": nr["time"],
            "in": list(nr["in"]),
            "inc": list(nr["inc"]),
            "out": list(nr["out"]),
            "outc": list(nr["outc"]),
            "handcraft": nr["handcraft"],
            "nonProd": rid in nonprod_mod,
            "enabled": enabled,
            "status": "启用" if enabled else "退役（MOD 旧配方）",
            "placement": nr["placement"] if enabled else "None",
            "row": nr["row"] if enabled else 0,
            "col": nr["col"] if enabled else 0,
            "declaredTech": nr["tech"],
            "note": "开局解锁（无需科技 1976）" if rid in ef_exclusive else "",
        }

    # 分子装配枢纽配方 163
    recipes[163] = {
        "id": 163,
        "source": "联动（DSP-MolecularHub）",
        "cn": "分子装配枢纽",
        "en": "Molecular Hub",
        "descCn": "由前置联动 MOD DSP-MolecularHub 注册；在 Vanilla(2) R4C10=2410 预留格位。",
        "type": 4,
        "time": 60,
        "in": [],
        "inc": [],
        "out": [6007],
        "outc": [1],
        "handcraft": False,
        "nonProd": False,
        "enabled": True,
        "status": "启用（联动保留）",
        "placement": "Buildings",
        "row": 4,
        "col": 10,
        "note": "极寒冻土遗迹预置，科技 1993 消耗 1×6007 手搓解锁；缺前置时自动关闭",
    }

    # 8. 科技树（原版 TechTreeRebalance 108 项 + MOD GeneratedTechs 56 项 + 1993 + 1415 隐藏）
    ttr_nc = strip_line_comments(read_text("Core/TechTreeRebalance.cs"))
    rebal_rows = {}
    for m in re.finditer(r"\bR\s*\(\s*(\d+)\s*,\s*(-?[\d.]+)f?\s*,\s*(-?[\d.]+)f?\s*\)", ttr_nc):
        rebal_rows[int(m.group(1))] = {"x": float(m.group(2)), "y": float(m.group(3)), "changed": False}
    for m in re.finditer(
        r"\bC\s*\(\s*(\d+)\s*,\s*(-?[\d.]+)f?\s*,\s*(-?[\d.]+)f?\s*,\s*(\d+)L?\s*,\s*new\s+int\[\]\s*\{([^}]*)\}\s*,\s*new\s+int\[\]\s*\{([^}]*)\}\s*,\s*new\s+int\[\]\s*\{([^}]*)\}\s*\)",
        ttr_nc,
    ):
        ints = lambda s: [int(x.strip()) for x in s.split(",") if x.strip()]
        rebal_rows[int(m.group(1))] = {
            "x": float(m.group(2)),
            "y": float(m.group(3)),
            "changed": True,
            "hash": int(m.group(4)),
            "pre": ints(m.group(5)),
            "items": ints(m.group(6)),
            "points": ints(m.group(7)),
        }

    mod_techs = {}
    for blk in parse_struct_blocks(read_text("Data/GeneratedTechs.cs"), "TechDef"):
        tid = get_int(blk, "Id")
        nk = get_str(blk, "NameKey")
        dk = get_str(blk, "DescKey")
        ck = get_str(blk, "ConclusionKey")
        mod_techs[tid] = {
            "id": tid,
            "cn": txt_map.get(nk, (get_str(blk, "Name"), ""))[0],
            "en": txt_map.get(nk, ("", get_str(blk, "Name")))[1],
            "descCn": txt_map.get(dk, ("", ""))[0],
            "conclCn": txt_map.get(ck, ("", ""))[0],
            "pre": get_int_array(blk, "Pre"),
            "preImp": [],
            "unlock": get_int_array(blk, "Unlock"),
            "items": get_int_array(blk, "Items"),
            "points": get_int_array(blk, "ItemPoints"),
            "hash": get_int(blk, "HashNeeded"),
            "x": get_float(blk, "X"),
            "y": get_float(blk, "Y"),
            "hidden": get_bool(blk, "Hidden"),
            "lab": get_bool(blk, "LabTech", True),
            "icon": get_str(blk, "Icon"),
        }

    # 构建完整 166 项科技集合（主表）
    techs: dict[int, dict] = {}
    for tid, rr in rebal_rows.items():
        vt = v_techs[tid]
        name = vt["Name"]
        if name.startswith("T") and len(name) > 1:
            name = name[1:]
        techs[tid] = {
            "id": tid,
            "source": "原版（*CHANGED*）" if rr["changed"] else "原版（重定位）",
            "cn": name,
            "en": name,
            "descCn": vt.get("Desc", ""),
            "pre": list(rr["pre"]) if rr["changed"] else list(vt["PreTechs"]),
            "preImp": list(vt["PreTechsImplicit"]),
            "items": list(rr["items"]) if rr["changed"] else list(vt["Items"]),
            "points": list(rr["points"]) if rr["changed"] else list(vt["ItemPoints"]),
            "hash": rr["hash"] if rr["changed"] else vt["HashNeeded"],
            "unlock": list(vt["UnlockRecipes"]),
            "x": rr["x"],
            "y": rr["y"],
            "isLab": bool(vt["IsLabTech"]),
            "hidden": bool(vt["IsHiddenTech"]),
            "obsolete": bool(vt["IsObsolete"]),
            "published": bool(vt["Published"]),
            "stage": stage_of_x(rr["x"]),
            "note": "黑雾隐藏科技" if vt["IsHiddenTech"] else "",
        }

    # 1413 钛矿冶炼 / 1415 移山填海工程（已隐藏屏蔽）
    for obs_id, obs_en, obs_desc in (
        (1413, "Titanium Smelting (Obsolete)", "已移出主科技树并设为隐藏/废弃；原前置引用改接 1914 钛资源利用。"),
        (1415, "Terrain Reform (Obsolete)", "0.18.1 起移出主科技树并设为隐藏/废弃（地基配方 112 停用）。"),
    ):
        vt_obs = v_techs[obs_id]
        techs[obs_id] = {
            "id": obs_id,
            "source": "原版（已屏蔽）",
            "cn": vt_obs["Name"][1:] if vt_obs["Name"].startswith("T") else vt_obs["Name"],
            "en": obs_en,
            "descCn": obs_desc,
            "pre": [],
            "preImp": [],
            "items": [],
            "points": [],
            "hash": 0,
            "unlock": [],
            "x": 0.0,
            "y": 0.0,
            "isLab": False,
            "hidden": True,
            "obsolete": True,
            "published": False,
            "stage": "隐藏",
            "note": "已屏蔽废弃",
        }

    for tid, mt in mod_techs.items():
        is_upg = tid == 3994
        techs[tid] = {
            "id": tid,
            "source": "MOD 无限升级" if tid == 3994 else ("MOD 废弃壳" if tid == 1982 else "MOD 新增"),
            "cn": mt["cn"],
            "en": mt["en"],
            "descCn": mt["descCn"],
            "pre": list(mt["pre"]),
            "preImp": list(mt["preImp"]),
            "items": list(mt["items"]),
            "points": list(mt["points"]),
            "hash": mt["hash"],
            "unlock": list(mt["unlock"]),
            "x": mt["x"],
            "y": mt["y"],
            "isLab": mt["lab"],
            "hidden": mt["hidden"],
            "icon": mt["icon"],
            "obsolete": tid == 1982,
            "published": tid != 1982,
            "stage": "UPG" if is_upg else ("隐藏" if tid == 1982 else stage_of_x(mt["x"])),
            "note": "旧档兼容空壳（已隐藏废弃）" if tid == 1982 else ("隐藏手搓科技，遗迹 2713 解锁" if tid == 1976 else ""),
        }

    # 1993 分子装配枢纽
    techs[1993] = {
        "id": 1993,
        "source": "联动（DSP-MolecularHub）",
        "cn": "分子装配枢纽",
        "en": "Molecular Hub",
        "descCn": "由 RelicTech1993 改造为机甲手搓消耗 1×6007 分子装配枢纽解锁。",
        "pre": [],
        "preImp": [],
        "items": [6007],
        "points": [100],
        "hash": 36,
        "unlock": [163],
        "x": 125.0,
        "y": -4.0,
        "isLab": False,
        "hidden": False,
        "obsolete": False,
        "published": True,
        "stage": "S7",
        "note": "手搓 1×6007 解锁（Hash=36×100/3600=1）",
    }

    # 运行期科技后置变更
    # a) 63 土法炼钢从 1411 解绑（开局手搓）
    if 63 in techs[1411]["unlock"]:
        techs[1411]["unlock"].remove(63)
    # b) MOD 配方挂载到原版科技（8189..8198）
    for rid, nr in new_recipes.items():
        if not (nr["retired"] or rid in retired_mod) and nr["tech"] > 0 and nr["tech"] in techs:
            if rid not in techs[nr["tech"]]["unlock"]:
                techs[nr["tech"]]["unlock"].append(rid)
    # c) 磁线圈 9 条改挂 1981 + 移除停用/退役配方
    for tid, t in techs.items():
        if tid != 1981:
            t["unlock"] = [r for r in t["unlock"] if r not in coil_rewire and r not in disabled_van and r not in retired_mod]
    for r in sorted(coil_rewire):
        if r not in techs[1981]["unlock"]:
            techs[1981]["unlock"].append(r)
    # d) 1704 解绑 78，1705 解绑 79（改挂 1995/1996）
    for tid, rem in ((1704, 78), (1705, 79)):
        if rem in techs[tid]["unlock"]:
            techs[tid]["unlock"].remove(rem)
    # f) Injector 运行期为原版科技 1142 追加解锁 {8255, 8256, 8263, 8264}
    for r in (8255, 8256, 8263, 8264):
        if r in new_recipes and r not in techs[1142]["unlock"]:
            techs[1142]["unlock"].append(r)
    # e) MassDriverTechPatch 覆盖 1605/1979
    techs[1605].update({
        "pre": [1979, 1414],
        "items": [6001, 6002, 6003, 6011, 6004, 6005],
        "points": [20] * 6,
        "hash": 360000,
        "x": 105.0,
        "y": 21.0,
        "stage": "S6",
        "descCn": txt_map["MechDawn_Tech_1605_Desc"][0],
        "note": "MassDriverTechPatch 覆盖：前置 1979/1414，六色矩阵各 2000",
    })
    techs[1979].update({
        "pre": [1604],
        "items": [6001, 6002, 6003],
        "points": [10] * 3,
        "hash": 216000,
        "x": 53.0,
        "y": 21.0,
        "stage": "S3",
        "descCn": txt_map["MechDawn_Tech_1979_Desc"][0],
        "note": "MassDriverTechPatch 覆盖：前置 1604，蓝红黄各 600",
    })
    # f) V050DataPostPass 覆盖 3994
    techs[3994].update({
        "pre": [],
        "preImp": [1963, 1508],
        "items": [6006],
        "points": [2],
        "hash": 0,
        "x": 13.0,
        "y": -55.0,
        "stage": "UPG",
        "note": "Level=1..10000, LevelCoef1=14400000 → 8000×level 宇宙矩阵/级；每级 +10% 物质重组炉速度（加法叠加）",
    })
    # f2) ReplaceStarterTechCoilsWithUnipolarMagnets: 非研究站早期科技 1202 → 1016
    for tid, t in techs.items():
        if not t["isLab"] and 1202 in t["items"]:
            t["items"] = [1016 if i == 1202 else i for i in t["items"]]
    # f3) RewireReplacedPreTechs: 1413 隐藏后改接 1914
    for tid, t in techs.items():
        t["pre"] = [1914 if p == 1413 else p for p in t["pre"]]
        t["preImp"] = [1914 if p == 1413 else p for p in t["preImp"]]
    if 1414 in techs and 1914 not in techs[1414]["preImp"]:
        techs[1414]["preImp"].append(1914)
    # g) NormalizeMatrixRequirements
    for tid, t in techs.items():
        if tid == 1993 or not t["isLab"] or not t["published"] or t["obsolete"]:
            continue
        it = t["items"]
        if 6006 in it:
            keep = [(i, p) for i, p in zip(t["items"], t["points"]) if i not in (6001, 6002, 6003, 6011, 6004, 6005)]
            t["items"] = [x[0] for x in keep]
            t["points"] = [x[1] for x in keep]
        elif (6004 in it or 6005 in it or tid == 1303) and 6011 not in it:
            pts = t["points"][0] if t["points"] else 10
            if 6003 in it:
                idx = it.index(6003) + 1
                t["items"].insert(idx, 6011)
                t["points"].insert(idx, pts)
            else:
                t["items"].append(6011)
                t["points"].append(pts)

    # 9. 运行期改造的原版升级科技附录信息（来自 TechTreeRebalance + LogisticsRebalanceFeature）
    lr_nc = strip_line_comments(read_text("Features/LogisticsRebalance/LogisticsRebalanceFeature.cs"))
    lr_vals = {}
    for m in re.finditer(r"\{\s*(\d+)\s*,\s*new\s+double\[\]\s*\{([^}]+)\}\s*\}", lr_nc):
        lr_vals[int(m.group(1))] = [x.strip() for x in m.group(2).split(",") if x.strip()]

    # 2901..2999 & 3404..3499
    upgrade_notes = []
    # 2901
    vt2901 = v_techs[2901]
    upgrade_notes.append((2901, "驱动引擎 Lv.1", "StripDriveEngineLv1CoalCost", "移除烟煤 (1006×150)，仅保留动力引擎 (1407×50)"))
    for tid in sorted(v_techs):
        vt = v_techs[tid]
        if not vt["Published"] or vt["IsObsolete"]:
            continue
        if (2902 <= tid <= 2906 or 3404 <= tid <= 3499 or (tid >= 2000 and any(f in (17, 27) for f in vt["UnlockFunctions"]))):
            if 6006 not in vt["Items"]:
                upgrade_notes.append((tid, vt["Name"].lstrip("T"), "UpgradeDriveEngineAndWarperTechs", "升级为六色引力矩阵 {6001,6002,6003,6011,6004,6005}"))
        if tid in lr_vals:
            upgrade_notes.append((tid, vt["Name"].lstrip("T"), "LogisticsRebalanceFeature", f"UnlockValues = [{', '.join(lr_vals[tid])}]（检测到 OrbitalRing 时自动跳过）"))

    # 10. 构建完整 265 项物品表（175 原版 + 89 MOD + 6007 分子装配枢纽）
    items: dict[int, dict] = {}
    for iid, vi in v_items.items():
        rn = van_renames.get(iid)
        cn = rn["cn"] if rn and rn["cn"] else vi["Name"]
        en = rn["en"] if rn and rn["en"] else vi["Name"]
        desc_cn = rn["descCn"] if rn and rn["descCn"] else vi.get("Description", "")
        if rn and rn["cn"] and rn["cn"] != vi["Name"]:
            src_cat = "原版改名"
        else:
            src_cat = "原版"
        if iid in gla_van_blds:
            pl_str = f"建筑页 (Vanilla 2) R{gla_van_blds[iid][0]}C{gla_van_blds[iid][1]}"
        elif vi["GridIndex"] > 0:
            p = vi["GridIndex"] // 1000
            r = (vi["GridIndex"] % 1000) // 100
            c = vi["GridIndex"] % 100
            pl_str = f"原版页{p} R{r}C{c}"
        else:
            pl_str = "—"
        items[iid] = {
            "id": iid,
            "docId": iid,
            "cn": cn,
            "en": en,
            "category": src_cat,
            "fluid": bool(vi["IsFluid"]),
            "stack": vi["StackSize"],
            "grid": pl_str,
            "buildBar": build_bar.get(iid, "原版默认" if vi["BuildIndex"] > 0 else "—"),
            "natural": natural_sources.get(iid, "—"),
            "descCn": desc_cn,
            "isBuilding": vi["BuildIndex"] > 0 or iid in gla_van_blds,
            "producedBy": [],
            "consumedBy": [],
        }

    for iid, md in mod_items.items():
        tab_name = "建筑页 (Vanilla 2)" if md["isBuilding"] else "机械黎明物品页 (MOD)"
        items[iid] = {
            "id": iid,
            "docId": md["docId"],
            "cn": md["cn"],
            "en": md["en"],
            "category": "MOD 建筑" if md["isBuilding"] else "MOD 材料",
            "fluid": md["fluid"],
            "stack": md["stack"],
            "grid": f"{tab_name} R{md['row']}C{md['col']}",
            "buildBar": build_bar.get(iid, "—"),
            "natural": natural_sources.get(iid, "—"),
            "descCn": md["descCn"],
            "isBuilding": md["isBuilding"],
            "producedBy": [],
            "consumedBy": [],
        }

    items[6007] = {
        "id": 6007,
        "docId": 6007,
        "cn": "分子装配枢纽",
        "en": "Molecular Hub",
        "category": "联动（DSP-MolecularHub）",
        "fluid": False,
        "stack": 10,
        "grid": "建筑页 (Vanilla 2) R4C10 (2410)",
        "buildBar": "戴森球 (第1排 第10格 / 前置)",
        "natural": "极寒冻土遗迹预置 1 座",
        "descCn": "由前置联动 MOD DSP-MolecularHub 注册；本 MOD 预留 2410 格位并将其解锁科技 1993 改为消耗 1×6007。",
        "isBuilding": True,
        "producedBy": [],
        "consumedBy": [],
    }

    # 反填配方产耗关系 & 配方解锁科技列表
    recipe_unlock_techs: dict[int, list[int]] = collections.defaultdict(list)
    for tid, t in sorted(techs.items()):
        if not t["published"] or t["obsolete"]:
            continue
        for rid in t["unlock"]:
            recipe_unlock_techs[rid].append(tid)

    for rid, r in sorted(recipes.items()):
        if not r["enabled"]:
            continue
        for iid in r["out"]:
            if iid in items:
                items[iid]["producedBy"].append(rid)
        for iid in r["in"]:
            if iid in items:
                items[iid]["consumedBy"].append(rid)

    return {
        "v_items": v_items,
        "v_recipes": v_recipes,
        "v_techs": v_techs,
        "text_entries": text_entries,
        "txt_map": txt_map,
        "van_renames": van_renames,
        "mod_items": mod_items,
        "mod_materials": mod_materials,
        "mod_buildings": mod_buildings,
        "items": items,
        "recipes": recipes,
        "techs": techs,
        "new_recipes": new_recipes,
        "edit_recipes": edit_recipes,
        "disabled_van": disabled_van,
        "retired_mod": retired_mod,
        "nonprod_mod": nonprod_mod,
        "coil_rewire": coil_rewire,
        "ef_exclusive": ef_exclusive,
        "recipe_unlock_techs": recipe_unlock_techs,
        "upgrade_notes": upgrade_notes,
        "gla_van_blds": gla_van_blds,
        "gla_rec_items": gla_rec_items,
        "gla_rec_blds": gla_rec_blds,
        "gla_rec_smelt": gla_rec_smelt,
        "gla_rec_chem": gla_rec_chem,
    }


def item_name(data, iid: int) -> str:
    it = data["items"].get(iid)
    return it["cn"] if it else f"UNKNOWN_{iid}"


def fmt_io(data, ids: list[int], counts: list[int]) -> str:
    if not ids:
        return "—"
    return " + ".join(f"{item_name(data, i)}({i})×{c}" for i, c in zip(ids, counts))


def fmt_tech_cost(data, t: dict) -> str:
    if t["id"] == 3994:
        return "宇宙矩阵(6006)×(8000×级数)（LevelCoef1=14,400,000, ItemPoints=2）"
    if not t["items"] or t["hash"] <= 0:
        return "—"
    parts = []
    for iid, pts in zip(t["items"], t["points"]):
        qty = t["hash"] * pts // 3600
        parts.append(f"{item_name(data, iid)}({iid})×{qty}")
    return " + ".join(parts)


# ────────────────────────────── 完整性硬断言 ──────────────────────────────

def verify_all(data) -> list[str]:
    errors = []

    # 1. 本地化文本检查
    entries = data["text_entries"]
    key_counts = collections.Counter(k for _, k, _, _ in entries)
    for k, c in key_counts.items():
        if c > 1:
            errors.append(f"重复本地化键: {k} ({c} 次)")
    cjk_re = re.compile(r"[\u4e00-\u9fff]")
    bad_patterns = [
        ("糖类俗称", re.compile(r"(?:蓝糖|红糖|黄糖|橙糖|紫糖|绿糖|白糖)")),
        ("已退役实体", re.compile(r"(?:烧结矿|阳极泥|尾煤|黎明之种|元素分离机|质能转化器|超级抽水机|移山填海)")),
        ("非流体旧文案", re.compile(r"(?:非流体|non-fluid)")),
        ("旧四氯化钛还原", re.compile(r"(?:四氯化钛还原|TiCl4 [Rr]eduction)")),
        ("金刚石碎石误写", re.compile(r"(?:金刚石碎石|diamond-crush)")),
    ]
    for ln, k, en, cn in entries:
        if not cn.strip():
            errors.append(f"GeneratedText L{ln} {k}: 中文为空")
        if not en.strip():
            errors.append(f"GeneratedText L{ln} {k}: 英文为空")
        if cjk_re.search(en):
            errors.append(f"GeneratedText L{ln} {k}: 英文包含中文: {en[:60]}")
        for label, rx in bad_patterns:
            if rx.search(cn) or rx.search(en):
                errors.append(f"GeneratedText L{ln} {k}: 命中禁忌词[{label}]")

    # 引用键覆盖 & 孤立键
    all_cs = [p for p in ROOT.rglob("*.cs") if not any(x in p.parts for x in ("obj", "bin", ".git", ".vs"))]
    non_text = "\n".join(p.read_text(encoding="utf-8", errors="replace") for p in all_cs if p != ROOT / "Data" / "GeneratedText.cs")
    lit_keys = set(re.findall(r'"(MechDawn_[A-Za-z0-9_]+)"', non_text))
    code_reg = set(re.findall(r'(?:Register|DspCoreLocalization\.Register)\s*\(\s*"(MechDawn_[A-Za-z0-9_]+)"', non_text))
    code_reg |= {"MechDawn_Advisor_Relic2713", "MechDawn_Advisor_Relic6007", "MechDawn_NativeCopperVein", "MechDawn_CopperVein_Rare"}
    known_used = set(lit_keys)
    for rid in set(data["new_recipes"]) | set(data["edit_recipes"]):
        known_used.add(f"MechDawn_Recipe_{rid}_Desc")
        known_used.add(f"MechDawn_Recipe_{rid}_Name")
    text_keys = set(data["txt_map"])
    for k in sorted(lit_keys - text_keys - code_reg):
        if not k.endswith("_"):
            errors.append(f"代码引用了缺失的本地化键: {k}")
    for k in sorted(text_keys - known_used):
        errors.append(f"GeneratedText 孤立未使用键: {k}")

    # RecipeTextOverrides 覆盖全部 181 MOD 配方
    rto_ids = set(int(x) for x in re.findall(r"\bRecipeId\s*=\s*(\d+)", read_text("Data/RecipeTextOverrides.cs")))
    miss_rto = sorted(set(data["new_recipes"]) - rto_ids)
    if miss_rto:
        errors.append(f"RecipeTextOverrides 缺失 MOD 配方: {miss_rto}")

    # 2. 图标检查
    icons_dir = ROOT / "Resources" / "icons"
    disk_icons = set(p.stem for p in icons_dir.glob("*.png"))
    expected_icons = {f"item_{iid}" for iid in data["mod_items"]}
    expected_icons |= {f"tech_{tid}" for tid, t in data["techs"].items() if t["source"] in ("MOD 新增", "MOD 无限升级") and not t.get("icon", "").startswith("Icons/Tech/")}
    expected_icons |= {"item_1002", "item_1011", "vein_1011"}
    miss_icons = sorted(expected_icons - disk_icons)
    extra_icons = sorted(disk_icons - expected_icons)
    if miss_icons:
        errors.append(f"缺失图标 ({len(miss_icons)}): {miss_icons}")
    if extra_icons:
        errors.append(f"孤立多余图标 ({len(extra_icons)}): {extra_icons}")

    # 3. 配方检查 + GridIndex 碰撞
    rec_slots = collections.defaultdict(list)
    for rid, r in data["recipes"].items():
        if not r["enabled"]:
            continue
        if len(r["in"]) != len(r["inc"]) or len(r["out"]) != len(r["outc"]):
            errors.append(f"配方 {rid} 输入/输出数组长度不匹配")
        if r["time"] <= 0:
            errors.append(f"配方 {rid} 工时非正: {r['time']}")
        for iid in r["in"] + r["out"]:
            if iid not in data["items"]:
                errors.append(f"配方 {rid} 引用不存在物品 {iid}")
        for c in r["inc"] + r["outc"]:
            if c <= 0:
                errors.append(f"配方 {rid} 数量非正: {c}")
        if r["placement"] != "None":
            rec_slots[(r["placement"], r["row"], r["col"])].append(rid)
    for slot, rids in rec_slots.items():
        if len(rids) > 1:
            errors.append(f"配方格位碰撞 {slot}: {rids}")

    # 4. 科技树检查（DAG / 坐标 / 隔断 / 成本 / 阶段一致性）
    dividers = {29.0, 49.0, 69.0, 81.0, 101.0, 121.0}
    p0_coords = collections.defaultdict(list)
    mstage = {6001: 1, 6002: 2, 6003: 3, 6011: 4, 6004: 5, 6005: 6, 6006: 7}
    for tid, t in data["techs"].items():
        if not t["published"] or t["obsolete"]:
            continue
        if tid != 3994:
            p0_coords[(t["x"], t["y"])].append(tid)
            if t["x"] in dividers:
                errors.append(f"科技 {tid} ({t['cn']}) 落在隔断列 X={t['x']}")
            if t["isLab"] and t["items"]:
                ms = [mstage[i] for i in t["items"] if i in mstage]
                st_num = int(t["stage"][1]) if t["stage"].startswith("S") else 0
                if ms and st_num and max(ms) != st_num and tid != 1:
                    errors.append(f"科技 {tid} ({t['cn']}) 阶段 {t['stage']} 与最高矩阵 S{max(ms)} 不一致")
        for p in t["pre"] + t["preImp"]:
            if p not in data["techs"]:
                # 允许引用升级页/原版科技 (如 2102, 3701)
                if p not in data["v_techs"]:
                    errors.append(f"科技 {tid} 前置 {p} 不存在")
            elif data["techs"][p]["obsolete"]:
                errors.append(f"科技 {tid} 前置指向已废弃科技 {p}")
        for i, pt in zip(t["items"], t["points"]):
            if t["hash"] > 0 and (t["hash"] * pt) % 3600 != 0:
                errors.append(f"科技 {tid} 矩阵消耗非整数: {t['hash']}*{pt}/3600")
    for xy, tids in p0_coords.items():
        if len(tids) > 1:
            errors.append(f"科技坐标碰撞 {xy}: {tids}")

    # DAG 环检测
    vis = {}
    def dfs(u, path):
        vis[u] = 1
        for p in data["techs"][u]["pre"] + data["techs"][u]["preImp"]:
            if p not in data["techs"]:
                continue
            if vis.get(p) == 1:
                errors.append(f"科技树 DAG 环: {path + [p]}")
            elif vis.get(p, 0) == 0:
                dfs(p, path + [p])
        vis[u] = 2
    for tid in data["techs"]:
        if vis.get(tid, 0) == 0:
            dfs(tid, [tid])

    # 5. MOD 物品无死胡同 / 无不可产
    special_sinks = {6011, 6188, 6189, 6211}
    tech_cons = set()
    for tid, t in data["techs"].items():
        if t["published"] and not t["obsolete"]:
            tech_cons.update(t["items"])
    for iid, md in data["mod_items"].items():
        it = data["items"][iid]
        if not it["producedBy"] and it["natural"] == "—":
            errors.append(f"MOD 物品不可产且无自然来源: {iid} {md['cn']}")
        if not md["isBuilding"] and not it["consumedBy"] and iid not in tech_cons and iid not in special_sinks:
            errors.append(f"MOD 材料无任何消费途径: {iid} {md['cn']}")

    return errors


# ────────────────────────────── Markdown & CSV 导出 ──────────────────────────────

def write_csv(path: pathlib.Path, headers: list[str], rows: list[list]):
    with path.open("w", encoding="utf-8-sig", newline="") as f:
        w = csv.writer(f)
        w.writerow(headers)
        w.writerows(rows)


def export_items(data):
    headers = ["ID", "DocId", "中文名", "英文名", "来源分类", "流体", "堆叠", "落格位置", "建造栏槽位", "自然获取/矿脉", "产出配方", "消耗配方", "简介"]
    rows = []
    # 排序：MOD建筑 → MOD材料 → 原版改名 → 联动 → 原版
    order_key = {"MOD 建筑": 0, "MOD 材料": 1, "联动（DSP-MolecularHub）": 2, "原版改名": 3, "原版": 4}
    sorted_items = sorted(data["items"].values(), key=lambda x: (order_key.get(x["category"], 9), x["id"]))
    for it in sorted_items:
        rows.append([
            it["id"],
            it["docId"],
            it["cn"],
            it["en"],
            it["category"],
            "是" if it["fluid"] else "否",
            it["stack"],
            it["grid"],
            it["buildBar"],
            it["natural"],
            ", ".join(map(str, it["producedBy"])) if it["producedBy"] else "—",
            ", ".join(map(str, it["consumedBy"])) if it["consumedBy"] else "—",
            it["descCn"].replace("\n", " "),
        ])
    write_csv(DOCS_DIR / f"机械黎明-物品清单-{MOD_VERSION}.csv", headers, rows)

    cnt_cat = collections.Counter(x["category"] for x in sorted_items)
    lines = [
        f"# 机械黎明 {MOD_VERSION} 全量物品表",
        "",
        f"> 生成时间：{datetime.date.today().isoformat()} ｜ 数据来源：`tools/export_catalog.py`（源码直读 + 运行期覆盖叠加）",
        f"> 合计 **{len(sorted_items)} 项物品**：MOD 建筑 **{cnt_cat['MOD 建筑']}** 座 + MOD 材料 **{cnt_cat['MOD 材料']}** 种（含化工矩阵 `6011`）+ 原版改名 **{cnt_cat['原版改名']}** 项 + 联动 **{cnt_cat['联动（DSP-MolecularHub）']}** 项 + 原版保留 **{cnt_cat['原版']}** 项。",
        f"> 机读清单：[机械黎明-物品清单-{MOD_VERSION}.csv](机械黎明-物品清单-{MOD_VERSION}.csv)",
        "",
    ]
    for title, pred in [
        (f"一、MOD 新增建筑（{cnt_cat['MOD 建筑']} 座）", lambda x: x["category"] == "MOD 建筑"),
        (f"二、MOD 新增材料（{cnt_cat['MOD 材料']} 种）", lambda x: x["category"] == "MOD 材料"),
        (f"三、联动与原版改名物品（{cnt_cat['联动（DSP-MolecularHub）'] + cnt_cat['原版改名']} 项）", lambda x: x["category"] in ("联动（DSP-MolecularHub）", "原版改名")),
        (f"四、原版保留物品（{cnt_cat['原版']} 项）", lambda x: x["category"] == "原版"),
    ]:
        sub = [x for x in sorted_items if pred(x)]
        lines += [
            f"## {title}",
            "",
            "| ID | 中文名 | 英文名 | 流体 | 堆叠 | 落格位置 | 建造栏 | 自然获取/矿脉 | 产出配方 | 消耗配方 |",
            "|---:|---|---|:---:|---:|---|---|---|---|---|",
        ]
        for it in sub:
            pstr = ", ".join(map(str, it["producedBy"][:8])) + ("…" if len(it["producedBy"]) > 8 else "") if it["producedBy"] else "—"
            cstr = ", ".join(map(str, it["consumedBy"][:8])) + ("…" if len(it["consumedBy"]) > 8 else "") if it["consumedBy"] else "—"
            lines.append(
                f"| {it['id']} | {it['cn']} | {it['en']} | {'是' if it['fluid'] else '否'} | {it['stack']} | "
                f"{it['grid']} | {it['buildBar']} | {it['natural']} | {pstr} | {cstr} |"
            )
        lines.append("")
    (DOCS_DIR / f"机械黎明-物品表-{MOD_VERSION}.md").write_text("\n".join(lines), encoding="utf-8")
    return headers, rows


def export_recipes(data):
    headers = [
        "ID", "中文名", "英文名", "来源/变更", "状态", "类型", "加工设施",
        "工时(s)", "工时(tick)", "原料", "产物", "解锁科技", "手搓", "防永动机(NonProductive)", "页签/格位", "备注",
    ]
    rows = []
    sorted_r = sorted(data["recipes"].values(), key=lambda x: x["id"])
    for r in sorted_r:
        tids = data["recipe_unlock_techs"].get(r["id"], [])
        if not r["enabled"]:
            unlock_str = "—（停用/退役）"
        elif r["id"] in data["ef_exclusive"]:
            t_str = ", ".join(f"{t} {data['techs'][t]['cn']}" for t in tids) if tids else ""
            unlock_str = f"开局解锁（无需科技 1976；关联 {t_str}）"
        elif not tids:
            unlock_str = "初始解锁（无需科技）"
        else:
            unlock_str = ", ".join(f"{t} {data['techs'][t]['cn']}" for t in tids if t in data["techs"])
        grid_str = f"{PLACEMENT_LABEL.get(r['placement'], r['placement'])} R{r['row']}C{r['col']}" if r["placement"] != "None" else "—"
        rows.append([
            r["id"],
            r["cn"],
            r["en"],
            r["source"],
            r["status"],
            RECIPE_TYPE_NAMES.get(r["type"], str(r["type"])),
            RECIPE_FACILITY_NAMES.get(r["type"], "—"),
            f"{r['time'] / 60:.2f}".rstrip("0").rstrip("."),
            r["time"],
            fmt_io(data, r["in"], r["inc"]),
            fmt_io(data, r["out"], r["outc"]),
            unlock_str,
            "是" if r["handcraft"] else "否",
            "是" if r["nonProd"] else "否",
            grid_str,
            r["note"],
        ])
    write_csv(DOCS_DIR / f"机械黎明-配方清单-{MOD_VERSION}.csv", headers, rows)

    active = [r for r in sorted_r if r["enabled"]]
    inactive = [r for r in sorted_r if not r["enabled"]]
    cnt_pl = collections.Counter(r["placement"] for r in active)
    lines = [
        f"# 机械黎明 {MOD_VERSION} 全量配方表",
        "",
        f"> 生成时间：{datetime.date.today().isoformat()} ｜ 数据来源：`tools/export_catalog.py`（含静态编辑 {len(data['edit_recipes'])} 条 + 运行期配方 `67` 原料 ×10 + `163` 分子装配枢纽）",
        f"> 合计 **{len(sorted_r)} 条配方**：启用 **{len(active)}** 条（物品页 `{cnt_pl['Items']}` + 建筑页 `{cnt_pl['Buildings']}` + 熔炼页 `{cnt_pl['Smelt']}` + 化工页 `{cnt_pl['Chemical']}`），停用/退役 **{len(inactive)}** 条（原版停用 {len(data['disabled_van'])} 条 `{sorted(data['disabled_van'])}` + MOD 退役 {len(data['retired_mod'])} 条 `{sorted(data['retired_mod'])}`）。",
        f"> 初始无科技配方（11 条）：原版 `5, 6, 50, 63(土法炼钢)` + MOD `8036, 8096, 8097, 8098, 8140, 8141, 8200`；元素熔炉专属配方（{len(data['ef_exclusive'])} 条）：`{sorted(data['ef_exclusive'])}`（`ElementFurnaceStartUnlock` 开局即解锁）。",
        f"> 防永动机 `NonProductive=true`（{len(data['nonprod_mod'])} 条 MOD）：`{sorted(data['nonprod_mod'])}`；磁线圈工业改挂科技 `1981`（{len(data['coil_rewire'])} 条原版）：`{sorted(data['coil_rewire'])}`。",
        f"> 机读清单：[机械黎明-配方清单-{MOD_VERSION}.csv](机械黎明-配方清单-{MOD_VERSION}.csv)",
        "",
    ]

    for pl_key, title in [
        ("Items", f"一、物品页（Vanilla 1，{cnt_pl['Items']} 条）"),
        ("Buildings", f"二、建筑页（Vanilla 2，{cnt_pl['Buildings']} 条）"),
        ("Smelt", f"三、熔炼页（MOD，{cnt_pl['Smelt']} 条）"),
        ("Chemical", f"四、化工页（MOD，{cnt_pl['Chemical']} 条）"),
    ]:
        sub = sorted([r for r in active if r["placement"] == pl_key], key=lambda x: (x["row"], x["col"], x["id"]))
        lines += [
            f"## {title}",
            "",
            "| 格位 | ID | 中文名 | 来源 | 类型 | 秒 | 原料 | 产物 | 解锁科技 | 手搓 | NP |",
            "|:---:|---:|---|---|---|---:|---|---|---|:---:|:---:|",
        ]
        for r in sub:
            tids = data["recipe_unlock_techs"].get(r["id"], [])
            if r["id"] in data["ef_exclusive"]:
                u_str = "开局(免1976)"
            elif not tids:
                u_str = "初始"
            else:
                u_str = ", ".join(f"{t}" for t in tids)
            sec = f"{r['time']/60:.2f}".rstrip("0").rstrip(".")
            lines.append(
                f"| R{r['row']}C{r['col']} | {r['id']} | {r['cn']} | {r['source']} | {RECIPE_TYPE_NAMES.get(r['type'], str(r['type'])).split(' ')[0]} | "
                f"{sec} | {fmt_io(data, r['in'], r['inc'])} | {fmt_io(data, r['out'], r['outc'])} | {u_str} | "
                f"{'✓' if r['handcraft'] else ''} | {'✓' if r['nonProd'] else ''} |"
            )
        lines.append("")

    lines += [
        f"## 五、停用与退役配方（{len(inactive)} 条）",
        "",
        "| ID | 中文名 | 来源 | 状态 |",
        "|---:|---|---|---|",
    ]
    for r in inactive:
        lines.append(f"| {r['id']} | {r['cn']} | {r['source']} | {r['status']} |")
    lines.append("")
    (DOCS_DIR / f"机械黎明-配方表-{MOD_VERSION}.md").write_text("\n".join(lines), encoding="utf-8")
    return headers, rows


def export_techs(data):
    headers = [
        "ID", "中文名", "英文名", "来源", "阶段", "坐标X", "坐标Y", "前置(显式)", "前置(隐式)",
        "哈希值", "研究消耗", "解锁配方", "隐藏", "废弃", "备注",
    ]
    rows = []
    stage_order = {"S1": 1, "S2": 2, "S3": 3, "S4": 4, "S5": 5, "S6": 6, "S7": 7, "UPG": 8, "隐藏": 9}
    sorted_t = sorted(data["techs"].values(), key=lambda t: (stage_order.get(t["stage"], 9), t["x"], t["y"], t["id"]))
    for t in sorted_t:
        unl = ", ".join(f"{r} {data['recipes'][r]['cn']}" for r in t["unlock"] if r in data["recipes"]) or "—"
        rows.append([
            t["id"],
            t["cn"],
            t["en"],
            t["source"],
            stage_label(t["stage"]) if t["stage"] != "隐藏" else "隐藏/废弃",
            t["x"],
            t["y"],
            ", ".join(map(str, t["pre"])) or "—",
            ", ".join(map(str, t["preImp"])) or "—",
            t["hash"],
            fmt_tech_cost(data, t),
            unl,
            "是" if t["hidden"] else "否",
            "是" if t["obsolete"] else "否",
            t["note"],
        ])
    write_csv(DOCS_DIR / f"机械黎明-科技清单-{MOD_VERSION}.csv", headers, rows)

    active_t = [t for t in sorted_t if t["published"] and not t["obsolete"]]
    obsolete_t = [t for t in sorted_t if not t["published"] or t["obsolete"]]
    active_p0 = [t for t in active_t if t["id"] != 3994]
    mod_p0 = [t for t in active_p0 if t["source"] == "MOD 新增"]
    van_p0 = [t for t in active_p0 if t["source"].startswith("原版")]
    lines = [
        f"# 机械黎明 {MOD_VERSION} 全量科技表",
        "",
        f"> 生成时间：{datetime.date.today().isoformat()} ｜ 数据来源：`tools/export_catalog.py`（叠加 `TechTreeRebalance`、`MassDriverTechPatch`、`V050DataPostPass`、`RelicTech1993`、`NormalizeMatrixRequirements`、`AppendVanillaTechUnlocks`）",
        f"> 合计 **{len(sorted_t)} 项**：活跃 **{len(active_t)}** 项（第 0 页 **{len(active_p0)}** 项 = 原版 {len(van_p0)}〔含 5 黑雾隐藏〕+ MOD {len(mod_p0)}〔含隐藏 `1976`〕+ 联动 `1993`；升级页无限科技 `3994` ×1）；隐藏/废弃壳 **{len(obsolete_t)}** 项（`1415` 移山填海工程、`1982` 旧档兼容壳）。",
        "> 6 道阶段垂直隔断：`X = 29 / 49 / 69 / 81 / 101 / 121`（零科技踩隔断列、零坐标重叠、零 DAG 环）。",
        f"> 机读清单：[机械黎明-科技清单-{MOD_VERSION}.csv](机械黎明-科技清单-{MOD_VERSION}.csv)",
        "",
    ]

    for st in ("S1", "S2", "S3", "S4", "S5", "S6", "S7", "UPG"):
        sub = [t for t in active_t if t["stage"] == st]
        lines += [
            f"## {stage_label(st)}（{len(sub)} 项）",
            "",
            "| ID | 中文名 | 来源 | 坐标 | 前置 | 哈希 | 研究消耗 | 解锁配方 | 备注 |",
            "|---:|---|---|:---:|---|---:|---|---|---|",
        ]
        for t in sub:
            pre_s = ", ".join(map(str, t["pre"])) or "—"
            if t["preImp"]:
                pre_s += f" (隐:{','.join(map(str, t['preImp']))})"
            unl_s = ", ".join(map(str, t["unlock"][:8])) + ("…" if len(t["unlock"]) > 8 else "") if t["unlock"] else "—"
            lines.append(
                f"| {t['id']} | {t['cn']} | {t['source']} | ({t['x']:g},{t['y']:g}) | {pre_s} | {t['hash']:,} | "
                f"{fmt_tech_cost(data, t)} | {unl_s} | {t['note']} |"
            )
        lines.append("")

    lines += [
        "## 隐藏 / 已屏蔽废弃科技（2 项）",
        "",
        "| ID | 中文名 | 状态 | 说明 |",
        "|---:|---|---|---|",
    ]
    for t in obsolete_t:
        lines.append(f"| {t['id']} | {t['cn']} | 隐藏/废弃 | {t['note']} |")
    lines.append("")

    lines += [
        "## 附录：运行期改造的原版升级页科技",
        "",
        "> 除上述 164 项活跃主科技外，以下原版升级科技会在加载期由 `TechTreeRebalance` / `LogisticsRebalanceFeature` 动态改写：",
        "",
        "| ID | 名称 | 修改模块 | 运行期变更 |",
        "|---:|---|---|---|",
    ]
    for tid, nm, mod_name, desc in data["upgrade_notes"]:
        lines.append(f"| {tid} | {nm} | `{mod_name}` | {desc} |")
    lines += [
        "",
        "> 通用矩阵归一化规则（`TechTreeRebalance.NormalizeMatrixRequirements`）：所有非 `1993` 研究站科技中，包含紫 (`6004`)/绿 (`6005`) 或为 `1303` 者自动补入 `6011` 化工矩阵；包含白 (`6006`) 者自动精简为纯宇宙矩阵 (`6006`)。",
        "",
    ]
    (DOCS_DIR / f"机械黎明-科技表-{MOD_VERSION}.md").write_text("\n".join(lines), encoding="utf-8")
    return headers, rows


# ────────────────────────────── 零依赖 OOXML .xlsx 生成器 ──────────────────────────────

def col_letter(idx: int) -> str:
    res = ""
    n = idx + 1
    while n > 0:
        n, r = divmod(n - 1, 26)
        res = chr(65 + r) + res
    return res


def build_xlsx(path: pathlib.Path, sheets: list[tuple[str, list[list]]]):
    shared: list[str] = []
    shared_idx: dict[str, int] = {}

    def intern(s: str) -> int:
        if s not in shared_idx:
            shared_idx[s] = len(shared)
            shared.append(s)
        return shared_idx[s]

    sheet_xmls = []
    for _name, grid in sheets:
        row_parts = []
        for r_i, row in enumerate(grid, 1):
            cells = []
            style_attr = ' s="1"' if r_i == 1 else ""
            for c_i, val in enumerate(row):
                ref = f"{col_letter(c_i)}{r_i}"
                if val is None or val == "":
                    continue
                if isinstance(val, bool):
                    sval = "是" if val else "否"
                    cells.append(f'<c r="{ref}" t="s"{style_attr}><v>{intern(sval)}</v></c>')
                elif isinstance(val, (int, float)) and not isinstance(val, bool):
                    cells.append(f'<c r="{ref}"{style_attr}><v>{val}</v></c>')
                else:
                    s = str(val)
                    cells.append(f'<c r="{ref}" t="s"{style_attr}><v>{intern(s)}</v></c>')
            row_parts.append(f'<row r="{r_i}">{"".join(cells)}</row>')
        sheet_xml = (
            '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
            '<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
            '<sheetViews><sheetView workbookViewId="0"><pane ySplit="1" topLeftCell="A2" activePane="bottomLeft" state="frozen"/></sheetView></sheetViews>'
            f'<sheetData>{"".join(row_parts)}</sheetData>'
            '</worksheet>'
        )
        sheet_xmls.append(sheet_xml)

    sst_items = "".join(
        f'<si><t xml:space="preserve">{xml_escape(s)}</t></si>' for s in shared
    )
    sst_xml = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        f'<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" count="{len(shared)}" uniqueCount="{len(shared)}">'
        f"{sst_items}</sst>"
    )

    styles_xml = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        '<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">'
        '<fonts count="2">'
        '<font><sz val="10"/><name val="Microsoft YaHei"/></font>'
        '<font><b/><sz val="10"/><name val="Microsoft YaHei"/><color rgb="FFFFFFFF"/></font>'
        '</fonts>'
        '<fills count="3">'
        '<fill><patternFill patternType="none"/></fill>'
        '<fill><patternFill patternType="gray125"/></fill>'
        '<fill><patternFill patternType="solid"><fgColor rgb="FF1F4E78"/></patternFill></fill>'
        '</fills>'
        '<borders count="1"><border><left/><right/><top/><bottom/><diagonal/></border></borders>'
        '<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>'
        '<cellXfs count="2">'
        '<xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>'
        '<xf numFmtId="0" fontId="1" fillId="2" borderId="0" xfId="0" applyFont="1" applyFill="1"/>'
        '</cellXfs>'
        '</styleSheet>'
    )

    wb_sheets = "".join(
        f'<sheet name="{xml_escape(name)}" sheetId="{i}" r:id="rId{i}"/>'
        for i, (name, _) in enumerate(sheets, 1)
    )
    wb_xml = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        '<workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" '
        'xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">'
        f'<sheets>{wb_sheets}</sheets></workbook>'
    )

    wb_rels = "".join(
        f'<Relationship Id="rId{i}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet{i}.xml"/>'
        for i in range(1, len(sheets) + 1)
    )
    n_s = len(sheets)
    wb_rels += f'<Relationship Id="rId{n_s+1}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>'
    wb_rels += f'<Relationship Id="rId{n_s+2}" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/sharedStrings" Target="sharedStrings.xml"/>'
    wb_rels_xml = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        f'<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">{wb_rels}</Relationships>'
    )

    root_rels_xml = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
        '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>'
        '</Relationships>'
    )

    overrides = "".join(
        f'<Override PartName="/xl/worksheets/sheet{i}.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>'
        for i in range(1, len(sheets) + 1)
    )
    ct_xml = (
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
        '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
        '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
        '<Default Extension="xml" ContentType="application/xml"/>'
        '<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>'
        '<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>'
        '<Override PartName="/xl/sharedStrings.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml"/>'
        f"{overrides}</Types>"
    )

    with zipfile.ZipFile(path, "w", compression=zipfile.ZIP_DEFLATED) as zf:
        zf.writestr("[Content_Types].xml", ct_xml)
        zf.writestr("_rels/.rels", root_rels_xml)
        zf.writestr("xl/workbook.xml", wb_xml)
        zf.writestr("xl/_rels/workbook.xml.rels", wb_rels_xml)
        zf.writestr("xl/styles.xml", styles_xml)
        zf.writestr("xl/sharedStrings.xml", sst_xml)
        for i, sx in enumerate(sheet_xmls, 1):
            zf.writestr(f"xl/worksheets/sheet{i}.xml", sx)


def export_xlsx(data, item_h, item_r, rec_h, rec_r, tech_h, tech_r):
    active_r = [r for r in data["recipes"].values() if r["enabled"]]
    cnt_pl = collections.Counter(r["placement"] for r in active_r)
    active_t = [t for t in data["techs"].values() if t["published"] and not t["obsolete"]]
    cnt_st = collections.Counter(t["stage"] for t in active_t)

    cnt_it_cat = collections.Counter(x["category"] for x in data["items"].values())
    readme_sheet = [
        ["机械黎明（Mechanical Dawn）全量物品 / 配方 / 科技总表", ""],
        ["MOD 版本", f"{MOD_VERSION}（粒子对撞机全面扩展 / 超导对撞机 Mk.II / 增产剂 Mk.IV / 岩浆冶金 / 黑雾白糖线 / 双倍产出）"],
        ["生成时间", datetime.datetime.now().strftime("%Y-%m-%d %H:%M:%S")],
        ["数据源", "tools/export_catalog.py 直接解析 C# 源码 + 原版 baseline JSON + 全部运行期后置覆盖"],
        ["物品总数", f"{len(data['items'])}（MOD 建筑 {cnt_it_cat['MOD 建筑']} + MOD 材料 {cnt_it_cat['MOD 材料']} + 原版改名 {cnt_it_cat['原版改名']} + 联动 {cnt_it_cat['联动（DSP-MolecularHub）']} + 原版保留 {cnt_it_cat['原版']}）"],
        ["配方总数", f"{len(data['recipes'])}（启用 {len(active_r)} + 停用/退役 {len(data['recipes']) - len(active_r)}）"],
        ["科技总数", f"{len(data['techs'])}（活跃 {len(active_t)} + 隐藏/废弃 {len(data['techs']) - len(active_t)}〔1415, 1982〕）"],
        ["运行期特殊改动", "配方 67（太阳能板）原料×10；2310 功耗 36 MW、2717 功耗 108 MW 且按 0.65× 缩小；2317/2319 双倍产出（限 productive）；科技 1142 追加 8255/8256/8263/8264；科技 2901 移除烟煤；2902–2999/3404–3499 升级六色引力矩阵；3501–3510 物流重平衡；3994 每级 +10% 速度"],
    ]

    summary_sheet = [
        ["维度", "分区", "数量", "备注"],
        ["合成器页签", "物品页 (Vanilla 1)", cnt_pl["Items"], "原版 + MOD 混合"],
        ["合成器页签", "建筑页 (Vanilla 2)", cnt_pl["Buildings"], "含 163 分子装配枢纽 (2410)"],
        ["合成器页签", "熔炼页 (MOD)", cnt_pl["Smelt"], "含元素熔炉直熔配方"],
        ["合成器页签", "化工页 (MOD)", cnt_pl["Chemical"], "原版 + MOD 化工/精炼"],
        ["科技阶段", "S1（X=5..25）", cnt_st["S1"], "电磁矩阵 / T0"],
        ["科技阶段", "S2（X=33..45）", cnt_st["S2"], "能量矩阵"],
        ["科技阶段", "S3（X=53..65）", cnt_st["S3"], "结构矩阵"],
        ["科技阶段", "S4（X=73..77）", cnt_st["S4"], "化工矩阵"],
        ["科技阶段", "S5（X=85..97）", cnt_st["S5"], "信息矩阵"],
        ["科技阶段", "S6（X=105..117）", cnt_st["S6"], "引力矩阵"],
        ["科技阶段", "S7（X=125..129）", cnt_st["S7"], "宇宙矩阵（含 1993）"],
        ["科技阶段", "升级页（3994）", cnt_st["UPG"], "物质重组速度（无限）"],
        ["隔断列", "X = 29/49/69/81/101/121", 0, "严格无科技落位"],
    ]

    build_xlsx(
        DOCS_DIR / f"机械黎明-配方科技总表-v{MOD_VERSION}.xlsx",
        [
            ("说明", readme_sheet),
            ("物品总表", [item_h] + item_r),
            ("配方总表", [rec_h] + rec_r),
            ("科技总表", [tech_h] + tech_r),
            ("阶段隔断与页签汇总", summary_sheet),
        ],
    )


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--verify", action="store_true", help="仅校验或生成后严格校验，有错误返回非 0")
    args = parser.parse_args()

    DOCS_DIR.mkdir(parents=True, exist_ok=True)
    data = load_all()
    errors = verify_all(data)

    item_h, item_r = export_items(data)
    rec_h, rec_r = export_recipes(data)
    tech_h, tech_r = export_techs(data)
    export_xlsx(data, item_h, item_r, rec_h, rec_r, tech_h, tech_r)

    print(f"EXPORTED 7 files to {DOCS_DIR} (version={MOD_VERSION}):")
    print(f"  Items={len(data['items'])} (MOD={len(data['mod_items'])}: mat={len(data['mod_materials'])}, bld={len(data['mod_buildings'])})")
    print(f"  Recipes={len(data['recipes'])} (active={sum(r['enabled'] for r in data['recipes'].values())}, disabled={sum(not r['enabled'] for r in data['recipes'].values())})")
    print(f"  Techs={len(data['techs'])} (active={sum(t['published'] and not t['obsolete'] for t in data['techs'].values())}, obsolete={sum(not t['published'] or t['obsolete'] for t in data['techs'].values())})")
    print(f"  TextEntries={len(data['text_entries'])}")

    if errors:
        print(f"\nVERIFY FAILED ({len(errors)} errors):")
        for e in errors:
            print("  [FAIL]", e)
        sys.exit(1)
    else:
        print("\nVERIFY PASSED: 0 errors across text, keys, icons, recipes, GridIndex, tech DAG, stage dividers, and item graph!")


if __name__ == "__main__":
    main()
