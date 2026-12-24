"""Build the standalone Windows rollback tool from frozen, local inputs."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
from urllib.request import urlopen
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "artifacts/legacy"
CSC = Path(os.environ["WINDIR"]) / "Microsoft.NET/Framework64/v4.0.30319/csc.exe"
LICENSES = {
    "BepInEx.txt": ("BepInEx/BepInEx/v5-lts/LICENSE", "E6E534EF6F4347B6449407EE046A3D09CB0174C6F688C996AD0BED94B74B3933"),
    "Doorstop.txt": ("NeighTools/UnityDoorstop/v4.5.0/LICENSE", "20C17D8B8C48A600800DFD14F95D5CB9FF47066A9641DDEAB48DC54AEC96E331"),
    "Harmony.txt": ("pardeike/Harmony/master/LICENSE", "A5883D0C45EB7E176D3D1631220E7F96E958E37064773D40245AE6DB560BBD6D"),
    "HarmonyX.txt": ("BepInEx/HarmonyX/v2.9.0/LICENSE", "7E54AB4766EF78637A05FB3454663A66DE6BB960DBD4C7088890ED76B0844F36"),
    "Mono.Cecil.txt": ("jbevain/cecil/0.10.4/LICENSE.txt", "13D58ECBED676511C0C4C4009BFF107025E50007FF5E7901DC562700EC62509E"),
    "MonoMod.txt": ("MonoMod/MonoMod/master/LICENSE", "0B64833222E3C6A426AD29362D26334619FE02EAF2B89EA9C37805521896C920"),
    "Doorstop-source.zip": ("https://codeload.github.com/NeighTools/UnityDoorstop/zip/refs/tags/v4.5.0",
                            "7F0C963104AA08BF5FEFEF8FF85E7FECD8306838F5AF3101487D9DB4E9188D63"),
}


def sha(data):
    return hashlib.sha256(data).hexdigest().upper()


def checked(data, expected):
    if sha(data) != expected:
        raise ValueError("Unexpected input SHA-256: " + sha(data))
    return data


def compile_cs(*args):
    subprocess.run([CSC, "/nologo", "/codepage:65001", "/optimize+", "/warnaserror+", *args],
                   cwd=ROOT, check=True)


def payload(package, cecil):
    checked(package.read_bytes(), "9A57D95185B9DFE1EAEB05426936FEA4EAC771DFA0179ED1C16FB3BA18A4302E")
    checked(cecil.read_bytes(), "7AE470288FFF4A402899C254D0A76CEFEF55877F5C54F96E83C797CC5BB6E2F6")
    shutil.copyfile(cecil, OUT / "Mono.Cecil.dll")
    compile_cs(f"/out:{OUT / 'Public.exe'}", f"/r:{OUT / 'Mono.Cecil.dll'}", ROOT / "build/LegacyPublic.cs")
    # Explicitly select binaries. No private relay configuration, helper
    # executables, logs, support scripts or installer metadata from the old ZIP.
    prefix = "DNO-Multiplayer-1.1.17-fairy-test/"
    result = {}
    with ZipFile(package) as source:
        for entry in json.loads(source.read(prefix + "manifest.json"))["Files"]:
            path = entry["Path"].replace("\\", "/")
            if not (path in {"winhttp.dll", "doorstop_config.ini", ".doorstop_version",
                             "BepInEx/config/BepInEx.cfg", "BepInEx/DnoCoopSupport/licenses/LiteNetLib.txt"}
                    or (path.startswith(("BepInEx/plugins/DnoCoop/", "BepInEx/patchers/DnoCoop/",
                                         "BepInEx/core/")) and path.endswith(".dll"))):
                continue
            data = checked(source.read(prefix + "payload/" + path), entry["SHA256"])
            if path.endswith("/DnoCoop.Runtime.dll"):
                original = OUT / "DnoCoop.Runtime.dll"
                original.write_bytes(data)
                subprocess.run([OUT / "Public.exe", original, OUT / "public.dll"], check=True)
                data = checked((OUT / "public.dll").read_bytes(),
                               "52737452C75C131AFE0B2F5B22AB65E5D9D6012CB452808D9AC5E1722BD679DC")
            result[path] = data
    if len(result) != 24:
        raise ValueError(f"Unexpected public payload ({len(result)})")
    for name, (url, digest) in LICENSES.items():
        local = OUT / name
        if not local.exists():
            if not url.startswith("https:"):
                url = "https://raw.githubusercontent.com/" + url
            with urlopen(url, timeout=60) as response:
                local.write_bytes(checked(response.read(), digest))
        result["BepInEx/DnoCoopSupport/licenses/" + name] = checked(local.read_bytes(), digest)
    return result


def released_mod(exe):
    # rollback-v1.0.0 / DNO-ARC-Rollback-1.0.1.exe. The first ZIP in this
    # exact assembly is the length-prefixed .NET resource "mod". Read it as
    # data only and preserve the hash used by existing installations.
    image = checked(exe.read_bytes(), "35DD9AD061A8613894EBF447F2CFAB69DC741ECDC20FA1FFD07A8DE488D6F51D")
    start = image.index(b"PK\x03\x04")
    size, = struct.unpack_from("<I", image, start - 4)
    return checked(image[start:start + size], "F74E23D5023EC7D2231F864FDE8E6669A70C78C7ACB6DAD5A4E8DA8E58C42EAB")


def main():
    args = argparse.ArgumentParser()
    args.add_argument("package", type=Path, nargs="?")
    args.add_argument("cecil", type=Path, nargs="?")
    args.add_argument("--from-release", type=Path, help="Use the verified public 1.0.1 EXE as a data source")
    inputs = args.parse_args()
    if (inputs.from_release and (inputs.package or inputs.cecil)) or (
            not inputs.from_release and not (inputs.package and inputs.cecil)):
        args.error("provide both package and cecil, or --from-release EXE")
    OUT.mkdir(parents=True, exist_ok=True)
    # SHA-1, length and path from depot 1272321 / manifest 4341634184111553815.
    inventory = (ROOT / "installer/Legacy/26811847.tsv").read_bytes()
    (OUT / "files.txt").write_bytes(checked(inventory, "7A6212730624DC14E8B9713942083F6291CB5F21C0DC6CB170364CD1A85E883F"))
    if inputs.from_release:
        (OUT / "mod.zip").write_bytes(released_mod(inputs.from_release))
    else:
        files = payload(inputs.package, inputs.cecil)
        with ZipFile(OUT / "mod.zip", "w") as archive:
            for name, data in sorted(files.items()):
                archive.writestr(ZipInfo(name), data, compress_type=ZIP_DEFLATED)
    digest = sha((OUT / "mod.zip").read_bytes())
    (OUT / "Payload.cs").write_text('static class Payload { public const string Hash = "' + digest + '"; }')
    exe = OUT / "DNO-ARC-Rollback-1.1.0.exe"
    compile_cs("/target:winexe", "/platform:x64", f"/out:{exe}",
               "/r:System.IO.Compression.dll", "/r:System.Windows.Forms.dll", "/r:System.Drawing.dll",
               f"/resource:{OUT / 'files.txt'},files", f"/resource:{OUT / 'mod.zip'},mod",
               OUT / "Payload.cs", *sorted((ROOT / "installer/Legacy").glob("*.cs")))
    print(exe, sha(exe.read_bytes()))


if __name__ == "__main__":
    main()
