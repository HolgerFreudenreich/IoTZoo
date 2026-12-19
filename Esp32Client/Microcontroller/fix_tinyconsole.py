from pathlib import Path

Import("env")

source = Path(env.subst("$PROJECT_LIBDEPS_DIR/$PIOENV/TinyConsole/src/TinyString.cpp"))
content = source.read_bytes()
updated = content

if b"#include <utility>" not in updated:
    include = b"#include <cstdlib>"
    if updated.count(include) != 1:
        raise RuntimeError(f"Unexpected TinyConsole source: {source}")
    newline = b"\r\n" if b"\r\n" in updated else b"\n"
    updated = updated.replace(include, include + newline + b"#include <utility>", 1)

old_signature = b"TinyString& TinyString::operator +=(int i)"
new_signature = b"TinyString& TinyString::operator +=(int32_t i)"
if updated.count(old_signature) == 1:
    updated = updated.replace(old_signature, new_signature, 1)
elif updated.count(new_signature) != 1:
    raise RuntimeError(f"Unexpected TinyConsole operator definition: {source}")

if updated != content:
    source.write_bytes(updated)
    print("Applied TinyConsole 0.4.3 compatibility fixes")
