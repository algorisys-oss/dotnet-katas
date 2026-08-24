#!/usr/bin/env bash
# WCAG contrast audit over the theme tokens in wwwroot/css/site.css, for both
# the dark and light palettes. Exits non-zero if any pair falls below its
# minimum (4.5:1 for text, 3:1 for interactive-control borders).
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."
exec python3 scripts/check-contrast.py
