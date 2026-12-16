"""Keep font requests on the site, including in DocFX's standalone demos."""

from pathlib import Path


# Block remote stylesheets before they can contact a font provider. DocFX
# embeds its heading icons as data URLs, and the WebAssembly demo uses fetch.
POLICY = (
    '<meta http-equiv="Content-Security-Policy" content="'
    "font-src 'self' data:; style-src 'self' 'unsafe-inline'; "
    "connect-src 'self'; frame-src 'self'"
    '">'
)


def apply_policy(page: Path) -> None:
    html = page.read_text(encoding="utf-8")
    before, head, after = html.partition("<head>")
    if not head:
        if page.name == "toc.html" and html.lstrip().startswith("<div"):
            return  # Navigation fragment loaded into a protected page.
        raise ValueError(f"Missing <head> in {page}")

    # Apply the policy before any stylesheets, preloads or scripts.
    if not after.lstrip().startswith(POLICY):
        page.write_text(before + head + "\n    " + POLICY + after, encoding="utf-8")


if __name__ == "__main__":
    site = Path(__file__).parent / "_site"
    if not (site / "index.html").is_file():
        raise SystemExit("Build the DocFX site first.")
    for page in site.rglob("*.html"):
        apply_policy(page)
