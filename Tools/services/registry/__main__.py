"""Entry point: `python3 -m registry` from Tools/services, or `python3 Tools/services/registry`.

The two-line path insert is what lets the second form work. Running a directory puts that
directory on `sys.path`, not its parent, so the package's own absolute imports would not
resolve without it.
"""

from __future__ import annotations

import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent.parent))

from registry.service import main  # noqa: E402

raise SystemExit(main())
