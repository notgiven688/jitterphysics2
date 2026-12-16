#!/bin/bash
set -e
cd "$(dirname "$0")"
docfx metadata
docfx build
python3 local_fonts.py
docfx serve _site
