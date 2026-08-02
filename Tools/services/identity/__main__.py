"""Entry point: `python3 -m identity` from Tools/services, or `python3 Tools/services/identity`.

The path insert is what lets the second form work: running a directory puts that directory
on `sys.path`, not its parent, so the package's own absolute imports would not resolve.
"""

from __future__ import annotations

import pathlib
import sys

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent.parent))

from identity.service import main  # noqa: E402

raise SystemExit(main())
