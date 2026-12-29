"""Draws the figures of the README from the summary of the study."""

from pathlib import Path

import matplotlib

matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.ticker import FuncFormatter, MultipleLocator

INK, MUTED, GRID = "#2b3044", "#5b6070", "#e3e5ea"
CHOSEN, OTHERS = "#257de0", "#b4b8c4"
STYLE = {
    "font.size": 11, "text.color": INK, "axes.labelcolor": MUTED, "xtick.color": MUTED, "ytick.color": INK,
    "axes.edgecolor": GRID, "axes.grid": True, "axes.axisbelow": True, "grid.color": GRID, "grid.linewidth": 0.8,
    "axes.spines.top": False, "axes.spines.right": False, "axes.titlesize": 12, "axes.titleweight": "bold",
    "axes.titlelocation": "left", "xtick.major.size": 0, "ytick.major.size": 0, "savefig.facecolor": "white",
}  # fmt: skip
PERCENT = FuncFormatter(lambda value, _: f"{100 * value:.0f} %")


def draw_tests(summary: dict, file: Path) -> None:
    """One panel for each test. A small dot is one run, the large dot is the middle of all runs with its interval."""
    methods = summary["methods"]
    rows = {key: len(methods) - 1 - number for number, key in enumerate(methods)}
    with plt.rc_context(STYLE):
        figure, panels = plt.subplots(
            1, len(summary["tests"]), figsize=(12, 4.4), sharey=True, layout="constrained",
            gridspec_kw={"width_ratios": [1.8] + [1] * (len(summary["tests"]) - 1)},
        )  # fmt: skip
        for panel, (test, title) in zip(panels, summary["tests"].items(), strict=True):
            for run in summary["runs"]:
                if run["method"] in rows:
                    spread = 0.22 * ((run["seed"] % 5) - 2) / 2
                    panel.scatter(run[test], rows[run["method"]] + spread, s=16, color=OTHERS, linewidths=0, zorder=2)
            for key, row in rows.items():
                result = methods[key]["tests"][test]
                panel.plot([result["low"], result["high"]], [row, row], color=CHOSEN, linewidth=2, zorder=3)
                panel.scatter(result["value"], row, s=90, color=CHOSEN, edgecolors="white", linewidths=2, zorder=4)
                if panel is panels[0]:
                    panel.annotate(f"{100 * result['value']:.0f} %", (1.03, row), va="center", fontweight="bold")
            if summary["baseline"] in methods:
                base = methods[summary["baseline"]]["tests"][test]["value"]
                panel.axvline(base, color=MUTED, linewidth=1.5, dashes=(6, 4), zorder=1)
            panel.set(title=title, xlim=(0, 1.0 if panel is not panels[0] else 1.14), ylim=(-0.6, len(rows) - 0.4))
            panel.xaxis.set_major_formatter(PERCENT)
            panel.xaxis.set_major_locator(MultipleLocator(0.25 if panel is panels[0] else 0.5))
            panel.grid(axis="y", visible=False)
        panels[0].set_yticks(list(rows.values()), [methods[key]["title"] for key in rows])
        figure.supxlabel("Attempts that reached the exit", color=MUTED, fontsize=11)
        _save(figure, file)


def draw_curves(summary: dict, file: Path) -> None:
    """One panel for each method, with the other methods in grey behind it."""
    methods = summary["methods"]
    with plt.rc_context(STYLE):
        figure, panels = plt.subplots(2, 3, figsize=(12, 6), sharex=True, sharey=True, layout="constrained")
        for panel, method in zip(panels.flat, methods.values(), strict=False):
            for other in methods.values():
                panel.plot(*_line(other), color=OTHERS, linewidth=1, zorder=2)
            steps, values = _line(method)
            points = method["curve"].values()
            low, high = [p["low"] for p in points], [p["high"] for p in points]
            panel.fill_between(steps, low, high, color=CHOSEN, alpha=0.15, linewidth=0, zorder=1)
            panel.plot(steps, values, color=CHOSEN, linewidth=2, marker="o", markersize=5, zorder=3)
            place = {"xytext": (8, 0), "textcoords": "offset points", "va": "center", "annotation_clip": False}
            panel.annotate(f"{100 * values[-1]:.0f} %", (steps[-1], values[-1]), fontweight="bold", **place)
            panel.set(title=method["title"], ylim=(0, 1), xlim=(0, max(steps) * 1.12))
            panel.xaxis.set_major_locator(MultipleLocator(1))
            panel.yaxis.set_major_locator(MultipleLocator(0.25))
            panel.yaxis.set_major_formatter(PERCENT)
        for panel in list(panels.flat)[len(methods) :]:
            panel.set_visible(False)
        figure.supxlabel("Million steps of practice", color=MUTED, fontsize=11)
        _save(figure, file)


def _line(method: dict) -> tuple[list[float], list[float]]:
    return [int(step) / 1e6 for step in method["curve"]], [point["value"] for point in method["curve"].values()]


def _save(figure, file: Path) -> None:
    file.parent.mkdir(parents=True, exist_ok=True)
    figure.savefig(file, dpi=150, metadata={"Software": None})
    plt.close(figure)
