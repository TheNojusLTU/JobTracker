import argparse
from pathlib import Path
import xml.etree.ElementTree as ET


def read_lines(report):
    for package in ET.parse(report).findall("./packages/package"):
        for source in package.findall("./classes/class"):
            for line in source.findall("./lines/line"):
                key = (package.attrib["name"], source.attrib["filename"], line.attrib["number"])
                yield key, int(line.attrib["hits"]) > 0


def main():
    parser = argparse.ArgumentParser(description="Check combined backend line coverage.")
    parser.add_argument("unit_report", type=Path)
    parser.add_argument("integration_report", type=Path)
    args = parser.parse_args()

    # Both suites instrument the same assembly. A source line counts once and is
    # covered if either suite records a hit.
    covered = {}
    for report in (args.unit_report, args.integration_report):
        try:
            lines = list(read_lines(report))
        except (OSError, ET.ParseError, KeyError, ValueError) as error:
            parser.exit(1, f"Cannot read coverage report {report}: {error}\n")
        if not lines:
            parser.exit(1, f"No executable lines in coverage report {report}.\n")
        for key, hit in lines:
            covered[key] = covered.get(key, False) or hit

    hits = sum(covered.values())
    total = len(covered)
    if hits * 100 < total * 80:
        parser.exit(1, f"Combined line coverage: {hits / total:.2%} ({hits}/{total}). Required: 80%.\n")
    print(f"Combined unit and integration line coverage: {hits / total:.2%} ({hits}/{total}).")


if __name__ == "__main__":
    main()
