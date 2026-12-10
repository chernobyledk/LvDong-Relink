"""Launch the installed AstrBot core under an Ivy-owned, per-account profile."""

import _thread
import json
import os
import re
import runpy
import sys
import threading
from pathlib import Path


def write_json(path, values):
    tmp = path.with_suffix(".ivy-tmp")
    tmp.write_text(json.dumps(values, ensure_ascii=False, indent=2), encoding="utf-8")
    os.replace(tmp, path)


def prepare(settings):
    profile = Path(settings["profile"]).resolve()
    data = profile / "data"
    data.mkdir(parents=True, exist_ok=True)
    config_file = data / "cmd_config.json"
    config = json.loads(config_file.read_text(encoding="utf-8-sig")) if config_file.exists() else {
        "dashboard": {"onboarding_pending": True},
        "provider_sources": [],
        "provider": [],
        "wake_prefix": ["!"],
    }
    if not isinstance(config, dict):
        raise ValueError("Invalid managed AstrBot configuration")
    dashboard = config.setdefault("dashboard", {})
    dashboard.update(enable=True, host="127.0.0.1", port=settings["dashboard"])
    adapters = config.setdefault("platform", [])
    adapter = next((value for value in adapters if value.get("id") == "ivy-onebot"), None)
    if adapter is None:
        adapter = {"id": "ivy-onebot"}
        adapters.append(adapter)
    adapter.update(type="aiocqhttp", enable=True, ws_reverse_host="127.0.0.1",
                   ws_reverse_port=settings["port"], ws_reverse_token=settings["token"])
    write_json(config_file, config)
    return profile


def main():
    package = Path(sys.argv[1]).resolve()
    settings = json.loads(sys.stdin.readline())
    for key in ("port", "dashboard"):
        if type(settings[key]) is not int or not 1024 <= settings[key] <= 65535:
            raise ValueError("Expected loopback listener ports")
    if not re.fullmatch(r"[0-9a-f]{32}", settings["token"]):
        raise ValueError("A managed adapter access token is required")
    profile = prepare(settings)
    os.environ["ASTRBOT_ROOT"] = str(profile)
    if settings.get("password"):
        os.environ["ASTRBOT_DASHBOARD_INITIAL_PASSWORD"] = settings["password"]
    os.chdir(package)
    sys.path.insert(0, str(package))
    main_file = package / "main.py"
    sys.argv = [str(main_file)]
    dashboard = settings.get("assets")
    if dashboard:
        sys.argv.extend(("--webui-dir", dashboard))

    def stop_after_parent_disconnect():
        sys.stdin.read()
        _thread.interrupt_main()

    threading.Thread(target=stop_after_parent_disconnect, daemon=True).start()
    print("ivy-astrbot: starting", flush=True)
    try:
        runpy.run_path(str(main_file), run_name="__main__")
    except KeyboardInterrupt:
        print("ivy-astrbot: stopped", flush=True)


if __name__ == "__main__":
    main()
