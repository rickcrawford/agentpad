#!/usr/bin/env python3
"""Generate deterministic Logi Options+ (.lp5) profiles for MX Creative Keypad and Dialpad.

Users can import these in Logi Options+ via `+ -> Import Profile` on macOS or Windows
to populate all 9 AgentPad keys (plus a Page 2 control deck) and Dialpad dials/buttons
without dragging individual actions.
"""
from __future__ import annotations

import json
import os
import sys
import zipfile
from pathlib import Path

ZIP_DATE = (2026, 1, 1, 0, 0, 0)
MODIFIED_UTC = "2026-01-01T00:00:00.000000Z"


def control(cid: int, press: str | None = None, rotate: str | None = None) -> dict:
    return {
        "$type": "Loupedeck.Service.Devices.Loupedeck7Devices.ProfileLayoutControl7, LoupedeckService",
        "controlId": cid,
        "pressAction": press,
        "rotateAction": rotate,
    }


def page(guid: str, display_name: str, controls: list[dict]) -> dict:
    return {
        "$type": "Loupedeck.Service.Devices.Loupedeck7Devices.ProfileLayoutPage7, LoupedeckService",
        "name": guid,
        "displayName": display_name,
        "description": None,
        "controls": controls,
    }


def build_archive(
    out_path: Path,
    *,
    pkg_guid: str,
    ws_guid: str,
    device_type: str,
    display_name: str,
    description: str,
    press_pages: list[dict],
    rotate_pages: list[dict],
    version: str = "1.0.0.0",
) -> None:
    yaml_text = (
        f"type: Profile5\n"
        f"name: {pkg_guid}\n"
        f"displayName: {display_name}\n"
        f"version: {version}\n"
    )
    advanced_json = json.dumps({"additionalPluginNames": ["AgentPad"]}, indent=2) + "\n"
    app_info = {
        "$type": "Loupedeck.Service.SupportedApplicationInfo, LoupedeckService",
        "name": "@_defaultmac",
        "displayName": "System plugin",
        "description": None,
        "deviceType": device_type,
        "nativePluginName": "DefaultMac",
        "hasNativePlugin": True,
        "processOrBundleName": None,
        "modes": [
            {
                "$type": "Loupedeck.Service.ApplicationMode, LoupedeckService",
                "name": "System",
                "parentModeName": None,
                "displayName": "System",
            }
        ],
        "defaultProfileName": pkg_guid,
        "isEnabled": True,
    }
    profile_info = {
        "$type": "Loupedeck.Service.ApplicationProfile, LoupedeckService",
        "name": pkg_guid,
        "profileFlags": "None",
        "displayName": display_name,
        "description": description,
        "deviceType": device_type,
        "applicationName": "@_defaultmac",
        "nativePluginName": "DefaultMac",
        "hasNativePlugin": True,
        "additionalNativePluginNames": ["AgentPad"],
        "lastModifiedTimeUtc": MODIFIED_UTC,
        "profileSettings": {
            "$type": "Loupedeck.DictionaryNoCase`1[[System.String, System.Private.CoreLib]], PluginApi"
        },
        "actionImages90": None,
        "actionImages60": None,
        "wheelImages": None,
        "actionColors": None,
        "layout": {
            "$type": "Loupedeck.Service.Devices.Loupedeck7Devices.ProfileLayout7, LoupedeckService",
            "deviceType": device_type,
            "profileFlags": "None",
            "layoutModes": [
                {
                    "$type": "Loupedeck.Service.Devices.Loupedeck7Devices.ProfileLayoutMode7, LoupedeckService",
                    "deviceType": device_type,
                    "modeName": "System",
                    "parentModeName": None,
                    "actions": None,
                    "dynamicButtonPages": None,
                    "dynamicEncoderPages": None,
                    "workspaces": [
                        {
                            "$type": "Loupedeck.Service.Devices.Loupedeck7Devices.ProfileLayoutWorkspace7, LoupedeckService",
                            "name": ws_guid,
                            "displayName": "AgentPad",
                            "description": None,
                            "pressPages": press_pages,
                            "rotatePages": rotate_pages,
                        }
                    ],
                    "homeWorkspaceName": ws_guid,
                }
            ],
            "folderPages": [],
        },
        "macroCommands": [],
        "macroAdjustments": [],
        "profileCommands": [],
        "profileAdjustments": [],
        "conversionHistory": "",
        "packageName": pkg_guid,
        "packageVersion": version,
        "profileActions": [],
    }

    entries = [
        ("metadata/LoupedeckPackage.yaml", yaml_text),
        ("metadata/AdvancedInfo.json", advanced_json),
        ("ApplicationInfo.json", json.dumps(app_info, indent=2) + "\n"),
        ("ProfileInfo.json", json.dumps(profile_info, indent=2) + "\n"),
    ]

    out_path.parent.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(out_path, "w") as zf:
        for arcname, content in entries:
            zi = zipfile.ZipInfo(arcname, date_time=ZIP_DATE)
            zi.compress_type = zipfile.ZIP_DEFLATED
            zi.external_attr = 0o644 << 16
            zf.writestr(zi, content.encode("utf-8"))


def main() -> int:
    repo = Path(__file__).resolve().parent.parent
    out_dir = Path(sys.argv[1]) if len(sys.argv) > 1 else repo / "profiles"

    keypad_page_1 = page(
        "A7E179AD00014B2CA901000000000001",
        "AgentPad",
        [
            control(i, press=f"$AgentPad___Loupedeck.AgentPadPlugin.AgentSlotCommand___{i + 1}")
            for i in range(9)
        ],
    )
    keypad_page_2 = page(
        "A7E179AD00024B2CA901000000000002",
        "Controls",
        [
            control(0, press="$AgentPad___Loupedeck.AgentPadPlugin.NextWaitingCommand"),
            control(1, press="$AgentPad___Loupedeck.AgentPadPlugin.DialpadButtonCommand___recommended"),
            control(2, press="$AgentPad___Loupedeck.AgentPadPlugin.ClearFinishedCommand"),
            control(3, press="$AgentPad___Loupedeck.AgentPadPlugin.DialpadButtonCommand___mode"),
            control(4, press="$AgentPad___Loupedeck.AgentPadPlugin.DialpadButtonCommand___effort"),
            control(5, press="$AgentPad___Loupedeck.AgentPadPlugin.IdleShowsCommand"),
            control(6, press="$AgentPad___Loupedeck.AgentPadPlugin.MotionCommand"),
            control(7, press="$AgentPad___Loupedeck.AgentPadPlugin.SetupHooksCommand"),
            control(8, press="$AgentPad___Loupedeck.AgentPadPlugin.PlayShowCommand___giant"),
        ],
    )
    keypad_page_3 = page(
        "A7E179AD00034B2CA901000000000003",
        "Pools & Gauges",
        [
            control(0, press="$AgentPad___Loupedeck.AgentPadPlugin.PoolControlCommand___pool_claude"),
            control(1, press="$AgentPad___Loupedeck.AgentPadPlugin.PoolControlCommand___pool_codex"),
            control(2, press="$AgentPad___Loupedeck.AgentPadPlugin.PoolControlCommand___pool_agy"),
            control(3, press="$AgentPad___Loupedeck.AgentPadPlugin.PoolControlCommand___pool_deepseek"),
            control(4, press="$AgentPad___Loupedeck.AgentPadPlugin.PoolControlCommand___meter_1"),
            control(5, press="$AgentPad___Loupedeck.AgentPadPlugin.PoolControlCommand___meter_2"),
            control(6, press="$AgentPad___Loupedeck.AgentPadPlugin.PoolControlCommand___pause"),
            control(7, press="$AgentPad___Loupedeck.AgentPadPlugin.PoolControlCommand___stop"),
            control(8, press="$AgentPad___Loupedeck.AgentPadPlugin.PoolControlCommand___ack_alerts"),
        ],
    )

    build_archive(
        out_dir / "AgentPad-Keypad.lp5",
        pkg_guid="A7E179AD70004C0DA901000000000070",
        ws_guid="A7E179AD70014C0DA901000000000070",
        device_type="Loupedeck70",
        display_name="AgentPad",
        description="Nine live keys and controls for coding agents and sub-agents",
        press_pages=[keypad_page_1, keypad_page_2, keypad_page_3],
        rotate_pages=[],
    )

    dialpad_buttons = page(
        "A7E179AD71024C0DA901000000000071",
        "Agent Buttons",
        [
            control(0, press="$AgentPad___Loupedeck.AgentPadPlugin.DialpadButtonCommand___recommended"),
            control(1, press="$AgentPad___Loupedeck.AgentPadPlugin.DialpadButtonCommand___confirm"),
            control(2, press="$AgentPad___Loupedeck.AgentPadPlugin.DialpadButtonCommand___mode"),
            control(3, press="$AgentPad___Loupedeck.AgentPadPlugin.DialpadButtonCommand___effort"),
        ],
    )
    dialpad_dials = page(
        "A7E179AD71034C0DA901000000000071",
        "Agent Dials",
        [
            control(0, rotate="$AgentPad___Loupedeck.AgentPadPlugin.AgentScrubDial"),
            control(1, rotate="$AgentPad___Loupedeck.AgentPadPlugin.AgentSteeringDial___effort"),
        ],
    )

    build_archive(
        out_dir / "AgentPad-Dialpad.lp5",
        pkg_guid="A7E179AD71004C0DA901000000000071",
        ws_guid="A7E179AD71014C0DA901000000000071",
        device_type="Loupedeck71",
        display_name="AgentPad",
        description="Rotary agent scrubber, effort roller, and quick-answer buttons",
        press_pages=[dialpad_buttons],
        rotate_pages=[dialpad_dials],
    )

    print(f"wrote {out_dir / 'AgentPad-Keypad.lp5'} and {out_dir / 'AgentPad-Dialpad.lp5'}")
    return 0


if __name__ == "__main__":
    os.chmod(__file__, 0o755) if os.access(__file__, os.W_OK) else None
    raise SystemExit(main())
