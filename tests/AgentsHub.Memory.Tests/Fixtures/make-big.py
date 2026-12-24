"""Writes big-247k.md: an invented card of about 247 KB of varied blocks (paragraphs, nested and ordered list items with
continuation lines, tables and fenced code holding [[ and ---, Why and How lines, headings).

Deterministic: the same Python 3 gives the same bytes. Run once and commit the output beside this script:
    python3 make-big.py
"""
import random

WORDS = ["alpha", "beta", "gamma", "delta", "epsilon", "zeta", "theta", "kappa", "lambda", "sigma", "omega",
         "river", "stone", "field", "garden", "window", "table", "chair", "lamp", "paper"]
TARGET = 247 * 1024


def sentence(rng, low, high):
    words = [rng.choice(WORDS) for _ in range(rng.randint(low, high))]
    return " ".join(words).capitalize() + "."


def section(rng, n):
    out = [f"## Section {n}", "",
           sentence(rng, 8, 12), sentence(rng, 8, 12), "",
           "- " + sentence(rng, 6, 9),
           "- " + sentence(rng, 6, 9),
           "  " + sentence(rng, 4, 6), "",
           "| a | b |", "|---|---|", f"| {rng.choice(WORDS)} | [[x-{n}]] |", "",
           "```text", "---", "[[not-a-link]]", "```", "",
           sentence(rng, 5, 8),
           "**Why:** " + sentence(rng, 5, 7),
           "**How to apply:** " + sentence(rng, 4, 6), "",
           "1. " + sentence(rng, 3, 5),
           "   - " + sentence(rng, 3, 5),
           "     " + sentence(rng, 2, 4),
           "2) " + sentence(rng, 3, 5), "",
           "~~~", "# not a heading", "~~~", ""]
    return out


def main():
    rng = random.Random(7)
    lines = ["---", "name: big-archive", "description: A large generated card for size tests", "metadata:",
             "  type: reference", "  generated: true", "---", ""]
    n = 1
    while len("\n".join(lines).encode("utf-8")) < TARGET:
        lines += section(rng, n)
        n += 1
    with open("big-247k.md", "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines))
        f.write("\n")


if __name__ == "__main__":
    main()
