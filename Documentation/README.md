# Viking documentation

Sphinx source for the Viking user, export, developer, server and deployment guides (`source/index.rst` is the front page). `IdentityServer-cert-renewal.md` is a stand-alone guide that Sphinx does not build.

## Build the HTML

1. Install Python 3 and the packages that `source/conf.py` loads:

   ```
   pip install sphinx sphinxcontrib-httpdomain sphinx-argparse
   ```

2. From this folder, build the HTML with either command:

   ```
   make.bat html
   python -m sphinx -b html source build/html
   ```

   `make.bat` (Windows) writes to `..\..\connectomes.github.io.viking\html`, a folder beside the repository checkout. The second command writes to `build/html` here (`build/` is git-ignored) and works on any platform.

3. Open `index.html` from the output folder in a browser.

The build succeeds with a few warnings about the existing pages. A change is good when it adds none. To see them, add `-W --keep-going`, which makes the command exit with a non-zero code while the warnings remain.

## Troubleshooting

| Error | Cause and fix |
|-------|---------------|
| `'sphinx-build' is not recognized` | Python's `Scripts` folder is not on `PATH`. Run `set SPHINXBUILD=python -m sphinx` before `make.bat html`. |
| `Could not import extension sphinxarg.ext` or `sphinxcontrib.httpdomain` | The packages in step 1 are missing; install them into the Python that runs the build. |
| `document isn't included in any toctree` | A new `.rst` page needs a line in the `toctree` of its section (for example `source/server/toctree.rst`). |
| Old pages remain in the output | Delete the output folder, or run `python -m sphinx -E -b html source build/html`, to rebuild from scratch. |
