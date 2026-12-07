#!/usr/bin/env python3
"""Package this fork's ready-to-play zip: package_release.py's files plus the tuned settings.

Usage: python tools/package_60fps.py 1.6.1-opt2
"""
import json
import re
import sys

import package_release as release

# The keys of fable2_config.toml that this fork ships with another value.
SETTINGS = {
    "disable_msaa": "true",
    "gpu_frame_sync": "false",
    "prefer_performance_cores": "true",
    "preload_game_data": "true",
}


def tuned(text):
    for key, value in SETTINGS.items():
        text, count = re.subn(rf"(?m)^{key} = \w+", f"{key} = {value}", text)
        if count != 1:
            raise SystemExit(f"package_60fps: {key} found {count} times in fable2_config.toml")
    return text


def main():
    version = sys.argv[1]
    root, build = release.ROOT, release.ROOT / "out/build/win-amd64-release"
    files = release.release_files(root, build, root / "out/tests/launcher-build/Fable2Launcher.exe")
    files["fable2_config.toml"] = tuned(files["fable2_config.toml"].read_text(encoding="utf8"))
    files["fable_2.toml"] = release.require(root / "config/60fps/fable_2.toml")
    # The launcher shows the version but can't parse one that doesn't start with a number,
    # so it never offers to replace this build with the original project's next release.
    info = json.loads(files[release.BUILD_INFO].read_text(encoding="utf8"))
    info["version"] = f"60fps {version}"
    files[release.BUILD_INFO] = json.dumps(info, indent=2)
    output = root / "out/dist-60fps"
    output.mkdir(parents=True, exist_ok=True)
    name = f"Fable_2_recomp_60fps_v{version}_windows"
    archive = output / f"{name}.zip"
    release.write_zip(archive, name, files)
    print(f"{release.sha256(archive)}  {archive}")


if __name__ == "__main__":
    main()
