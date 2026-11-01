#!/usr/bin/env python3
"""Builds the interface fonts under Resources/Carrom/UI/Fonts.

  CarromIcons.ttf  Material Symbols Rounded (Apache 2.0), cut down to the names
                   in ICONS, at FILL=1 wght=600 opsz=48, with the filled
                   alternates baked into the cmap, plus icons.json (name -> codepoint).
  Baloo2-ExtraBold Baloo 2 (OFL) instanced at wght 800, Latin only.
  Poppins-*        Poppins Regular and SemiBold (OFL), Latin only.

Why bake the alternates: Material Symbols fills some icons by swapping in a
different glyph through a GSUB feature variation ('rclt' when FILL >= 0.99).
Unity's text engine looks a codepoint up in the cmap and never runs that
feature, so those icons would stay outlined. The cmap is pointed straight at
the filled glyph instead.

Sources are pinned to commits and downloaded with a neutral User-Agent.
Needs fontTools (and certifi on python.org builds): run it in a venv.

  python3 tools/make_icon_font.py [--cache DIR]
"""
import argparse
import json
import os
import shutil
import ssl
import sys
import tempfile
import urllib.request

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib import instancer

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUT = os.path.join(ROOT, "unity/Assets/Carrom/Resources/Carrom/UI/Fonts")
UA = "carrom-guys-dev"

ICONS_COMMIT = "737e3324305806514d7909874fa1818ae1808232"
FONTS_COMMIT = "8b0a1d0f5983c89bc2b93f1b5fb55f9e252744b5"
ICONS_BASE = f"https://raw.githubusercontent.com/google/material-design-icons/{ICONS_COMMIT}"
FONTS_BASE = f"https://raw.githubusercontent.com/google/fonts/{FONTS_COMMIT}/ofl"
SYMBOLS = "variablefont/MaterialSymbolsRounded%5BFILL%2CGRAD%2Copsz%2Cwght%5D"

# Every icon the interface may ask for by name. Add a name, rerun, commit the outputs.
ICONS = sorted(set("""
    add add_circle adjust alarm anchor arrow_back arrow_back_ios_new arrow_forward
    arrow_forward_ios auto_awesome award_star bar_chart bolt calendar_month card_giftcard
    celebration check check_circle chevron_left chevron_right circle close cloud_off
    confirmation_number crown deployed_code diamond directions_boat double_arrow edit
    emoji_events emoji_people expand_more face favorite featured_seasonal_and_gifts flag
    flag_circle grade group groups help history home hotel_class hourglass_top info
    inventory_2 kid_star leaderboard lightbulb local_cafe local_fire_department
    local_police location_on lock lock_open logout map menu military_tech
    monetization_on more_vert movie my_location notifications package_2 paid pause
    pause_circle person person_add play_arrow play_circle psychology public redeem
    refresh remove replay restart_alt route sailing savings schedule school sell
    settings share shield shopping_bag smart_toy social_leaderboard speed sports_esports
    sports_score stadium star stars storefront swap_horiz swords sync target task_alt
    timer toll tour trending_up trophy verified videocam visibility volume_off volume_up
    vibration whatshot wifi_off workspace_premium
    style palette badge chat mood account_circle arrow_upward arrow_downward timer_off block
    done_all sentiment_very_satisfied hourglass_empty auto_stories menu_book campaign
    rocket_launch forum emoji_emotions keyboard_double_arrow_up expand_less
    radio_button_unchecked podium
    grid_view location_city skip_next touch_app percent content_copy format_quote search
    north east keyboard_arrow_up history_edu
    error train factory temple_hindu mosque castle fort landscape agriculture park waves
    beach_access tram apartment account_balance water language privacy_tip description gavel
    open_in_new support_agent ios_share person_search travel_explore explore signpost
    mic mic_off headphones bluetooth phone_in_talk
""".split()))

# Latin, Latin-1, Latin Extended-A, general punctuation, currency (₹), arrows and a few symbols.
TEXT_UNICODES = "U+0020-007E,U+00A0-017F,U+2010-2044,U+2070-209F,U+20A0-20C0,U+2122,U+2190-2199,U+2212,U+2215,U+221E,U+25B2-25BF,U+25CF,U+2605-2606,U+2713-2714"


def fetch(url, dest):
    if os.path.exists(dest) and os.path.getsize(dest) > 0:
        return dest
    print("download", url)
    req = urllib.request.Request(url, headers={"User-Agent": UA})
    context = None
    try:  # python.org builds on macOS ship without a CA bundle
        import certifi
        context = ssl.create_default_context(cafile=certifi.where())
    except ImportError:
        pass
    with urllib.request.urlopen(req, context=context) as r, open(dest + ".part", "wb") as f:
        shutil.copyfileobj(r, f)
    os.replace(dest + ".part", dest)
    return dest


def filled_alternates(font):
    """glyph -> filled glyph, from the GSUB feature variation that applies at FILL=1."""
    gsub = font["GSUB"].table
    if gsub.FeatureVariations is None:
        return {}
    axes = [a.axisTag for a in font["fvar"].axes]
    fill = axes.index("FILL")
    swap = {}
    for record in gsub.FeatureVariations.FeatureVariationRecord:
        conds = record.ConditionSet.ConditionTable
        if not any(c.AxisIndex == fill and c.FilterRangeMinValue > 0.5 for c in conds):
            continue
        for sub in record.FeatureTableSubstitution.SubstitutionRecord:
            for li in sub.Feature.LookupListIndex:
                lookup = gsub.LookupList.Lookup[li]
                for st in lookup.SubTable:
                    if lookup.LookupType == 7:  # extension
                        st = st.ExtSubTable
                    mapping = getattr(st, "mapping", None)
                    if mapping:
                        swap.update(mapping)
    return swap


def icon_font(cache):
    src = fetch(f"{ICONS_BASE}/{SYMBOLS}.ttf", os.path.join(cache, "MaterialSymbolsRounded.ttf"))
    points = fetch(f"{ICONS_BASE}/{SYMBOLS}.codepoints", os.path.join(cache, "MaterialSymbolsRounded.codepoints"))
    fetch(f"{ICONS_BASE}/LICENSE", os.path.join(cache, "MaterialSymbols-LICENSE"))

    codepoints = {}
    with open(points) as f:
        for line in f:
            name, cp = line.split()
            codepoints[name] = int(cp, 16)
    missing = [n for n in ICONS if n not in codepoints]
    if missing:
        sys.exit(f"not in Material Symbols: {missing}")

    font = TTFont(src)
    swap = filled_alternates(font)
    cmap = font.getBestCmap()
    wanted = {codepoints[n] for n in ICONS}
    baked = 0
    for table in font["cmap"].tables:
        if not table.isUnicode():
            continue
        for cp in list(table.cmap):
            if cp in wanted and table.cmap[cp] in swap:
                table.cmap[cp] = swap[table.cmap[cp]]
                baked += 1
    print(f"baked {baked} filled alternates")

    font = instancer.instantiateVariableFont(font, {"FILL": 1, "wght": 600, "opsz": 48, "GRAD": 0})
    options = subset.Options()
    options.layout_features = []  # no ligatures or variations needed: icons are looked up by codepoint
    options.name_IDs = ["*"]
    options.notdef_outline = True
    options.glyph_names = False
    sub = subset.Subsetter(options)
    sub.populate(unicodes=sorted(wanted))
    sub.subset(font)
    name = font["name"]
    for rec in list(name.names):
        if rec.nameID in (1, 4, 16):
            name.setName("Carrom Icons", rec.nameID, rec.platformID, rec.platEncID, rec.langID)
        elif rec.nameID == 6:
            name.setName("CarromIcons", rec.nameID, rec.platformID, rec.platEncID, rec.langID)
    font.recalcTimestamp = False  # same inputs, same bytes: reruns leave git clean
    font.save(os.path.join(OUT, "CarromIcons.ttf"))

    with open(os.path.join(OUT, "icons.json"), "w") as f:
        json.dump({n: f"{codepoints[n]:04x}" for n in ICONS}, f, indent=1, sort_keys=True)
        f.write("\n")
    with open(os.path.join(cache, "MaterialSymbols-LICENSE")) as f:
        licence = f.read()
    with open(os.path.join(OUT, "CarromIcons-LICENSE.txt"), "w") as f:
        f.write(
            "CarromIcons.ttf is a modified version of Material Symbols Rounded by Google\n"
            f"(https://github.com/google/material-design-icons, commit {ICONS_COMMIT}).\n"
            "Modifications by Carrom Guys: instanced at FILL=1, wght=600, opsz=48, GRAD=0;\n"
            "the filled glyph alternates mapped directly in the cmap; subset to the icons\n"
            "listed in icons.json; renamed \"Carrom Icons\". Built by tools/make_icon_font.py.\n\n"
            + licence
        )
    print(f"CarromIcons.ttf: {len(ICONS)} icons")


def text_fonts(cache):
    options = subset.Options()
    options.layout_features = ["kern", "liga", "calt", "ccmp", "locl", "mark", "mkmk", "tnum", "lnum"]
    options.name_IDs = ["*"]
    options.notdef_outline = True

    def cut(font, out):
        sub = subset.Subsetter(options)
        sub.populate(unicodes=subset.parse_unicodes(TEXT_UNICODES))
        sub.subset(font)
        font.recalcTimestamp = False
        font.save(os.path.join(OUT, out))

    baloo = fetch(f"{FONTS_BASE}/baloo2/Baloo2%5Bwght%5D.ttf", os.path.join(cache, "Baloo2-VF.ttf"))
    font = instancer.instantiateVariableFont(TTFont(baloo), {"wght": 800}, updateFontNames=False)
    name = font["name"]
    for rec in list(name.names):
        if rec.nameID in (2, 17):
            name.setName("ExtraBold", rec.nameID, rec.platformID, rec.platEncID, rec.langID)
        elif rec.nameID in (4,):
            name.setName("Baloo 2 ExtraBold", rec.nameID, rec.platformID, rec.platEncID, rec.langID)
        elif rec.nameID == 6:
            name.setName("Baloo2-ExtraBold", rec.nameID, rec.platformID, rec.platEncID, rec.langID)
    font["OS/2"].usWeightClass = 800
    cut(font, "Baloo2-ExtraBold.ttf")
    shutil.copy(fetch(f"{FONTS_BASE}/baloo2/OFL.txt", os.path.join(cache, "Baloo2-OFL.txt")), os.path.join(OUT, "Baloo2-OFL.txt"))

    for style in ("Regular", "SemiBold"):
        src = fetch(f"{FONTS_BASE}/poppins/Poppins-{style}.ttf", os.path.join(cache, f"Poppins-{style}.ttf"))
        cut(TTFont(src), f"Poppins-{style}.ttf")
    shutil.copy(fetch(f"{FONTS_BASE}/poppins/OFL.txt", os.path.join(cache, "Poppins-OFL.txt")), os.path.join(OUT, "Poppins-OFL.txt"))
    print("text fonts: Baloo2-ExtraBold, Poppins-Regular, Poppins-SemiBold")


def main():
    ap = argparse.ArgumentParser(description=__doc__.split("\n")[0])
    ap.add_argument("--cache", default=os.path.join(tempfile.gettempdir(), "carrom-font-cache"))
    args = ap.parse_args()
    os.makedirs(args.cache, exist_ok=True)
    os.makedirs(OUT, exist_ok=True)
    icon_font(args.cache)
    text_fonts(args.cache)


if __name__ == "__main__":
    main()
