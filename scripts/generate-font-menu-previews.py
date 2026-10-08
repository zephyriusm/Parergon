"""Generate small, genuine Regular instances for Avalonia font menu labels.

Requires fonttools 4.66.1. This is an offline asset-generation step; the app
continues using the original registered fonts for all watermark rendering.
"""

import argparse
from pathlib import Path

from fontTools import subset
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont


PREVIEWS = (
    ("Montserrat-VariableFont_wght.ttf", 0, 4, "Montserrat-Regular.ttf", "Watermark Menu Montserrat"),
    ("SourceHanSans-VF.otf.ttc", 2, 4, "SourceHanSansSC-Regular.otf", "Watermark Menu Han Sans SC"),
    ("SourceHanSerif-VF.otf.ttc", 2, 3, "SourceHanSerifSC-Regular.otf", "Watermark Menu Han Serif SC"),
)


def generate_preview(font_directory: Path, output_directory: Path, specification: tuple) -> None:
    source_name, face_index, instance_index, output_name, family_name = specification
    output_path = output_directory / output_name
    if output_path.exists():
        raise FileExistsError(f"Refusing to overwrite {output_path}; use a new --output-directory.")
    with TTFont(font_directory / source_name, fontNumber=face_index, recalcTimestamp=False) as font:
        location = font["fvar"].instances[instance_index - 1].coordinates
        if location != {"wght": 400.0}:
            raise ValueError(f"Unexpected Regular instance in {source_name}: {location}")

        # Subset before instancing so the large SC collections need only process
        # menu glyphs. Keep attribution and license records in every language.
        options = subset.Options()
        options.name_IDs = ["*"]
        options.name_languages = ["*"]
        options.name_legacy = True
        options.recalc_timestamp = False
        options.drop_tables += ["VORG", "VVAR", "vhea", "vmtx"]
        subsetter = subset.Subsetter(options=options)
        subsetter.populate(unicodes=range(0x20, 0x7F))
        subsetter.subset(font)
        instantiateVariableFont(font, location, inplace=True, downgradeCFF2="CFF2" in font)

        # Private family names distinguish these ASCII derivatives from the
        # original fonts and respect Adobe's Reserved Font Name "Source".
        postscript_name = family_name.replace(" ", "") + "-Regular"
        names = {
            1: family_name,
            2: "Regular",
            3: f"Watermark.MenuPreview.1;{postscript_name}",
            4: f"{family_name} Regular",
            6: postscript_name,
            16: family_name,
            17: "Regular",
        }
        name_table = font["name"]
        for record in name_table.names:
            if record.nameID in names:
                record.string = names[record.nameID].encode(record.getEncoding())
        for name_id, value in names.items():
            name_table.setName(value, name_id, 3, 1, 0x0409)
        if "CFF " in font:
            cff = font["CFF "].cff
            cff.fontNames[0] = postscript_name
            cff.topDictIndex[0].FamilyName = family_name
            cff.topDictIndex[0].FullName = names[4]
            cff.topDictIndex[0].Weight = "Regular"

        if "fvar" in font or font["OS/2"].usWeightClass != 400:
            raise ValueError(f"Failed to produce a static Regular font for {source_name}")
        if not set(range(0x20, 0x7F)).issubset(font.getBestCmap()):
            raise ValueError(f"Missing ASCII menu glyphs in {source_name}")
        font.save(output_path)
        print(f"{output_path}: {output_path.stat().st_size} bytes, face {face_index}, instance {instance_index}")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--font-directory", type=Path,
                        default=Path(__file__).resolve().parents[1] / "assets" / "fonts")
    parser.add_argument("--output-directory", type=Path)
    arguments = parser.parse_args()
    output_directory = arguments.output_directory or arguments.font_directory / "previews"
    for specification in PREVIEWS:
        output_path = output_directory / specification[3]
        if output_path.exists():
            parser.error(f"Refusing to overwrite {output_path}; use a new --output-directory.")
    output_directory.mkdir(parents=True, exist_ok=True)
    for specification in PREVIEWS:
        generate_preview(arguments.font_directory, output_directory, specification)


if __name__ == "__main__":
    main()
