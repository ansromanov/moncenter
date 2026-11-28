default:
    @just --list

# the full local gate; CI runs the same checks
check: lint file-size test tests-changed

# ruff (pyflakes, pycodestyle) and shellcheck
lint:
    ruff check app tests
    shellcheck install.sh tests/run.sh

# files stay at or below 800 lines
file-size:
    python3 scripts/check-file-size.py

# parsers, QML load (offscreen) and installer checks; no monitor needed
test:
    tests/run.sh

# install for the current user
install:
    ./install.sh

# a change to production code comes with a test (see AGENTS.md)
tests-changed base="origin/main":
    python3 scripts/require-tests.py {{base}}
