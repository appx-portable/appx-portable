"""Pinned Wine Mono DEP correction, patched runtime and their packaged provenance."""
import hashlib
import importlib.util
import io
import json
from pathlib import Path
import struct
import sys
import tarfile
import tempfile
import unittest
from unittest.mock import patch

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location("package_wine_clr", ROOT / "scripts/package-wine-clr.py")
package = importlib.util.module_from_spec(spec)
spec.loader.exec_module(package)
ASSEMBLY = "Contents/Resources/wine/share/wine/mono/wine-mono-11.3.0/lib/mono/gac/Accessibility/4.0.0.0__b03f5f7f11d50a3a/Accessibility.dll"
RUNTIME = "Contents/Resources/wine/share/wine/mono/wine-mono-11.3.0/bin/libmono-2.0-x86.dll"


def digest(data):
    return hashlib.sha256(data).hexdigest()


def fixture():
    data = bytearray((i % 251 for i in range(512)))
    data[:2] = b"MZ"
    struct.pack_into("<I", data, 0x3c, 0x80)
    data[0x80:0x84] = b"PE\0\0"
    struct.pack_into("<H", data, 0x80 + 24, 0x10b)
    struct.pack_into("<H", data, 0x80 + 24 + 70, 0x8040)
    corrected = bytearray(data)
    struct.pack_into("<H", corrected, 0x80 + 24 + 70, 0x8140)
    return bytes(data), bytes(corrected)


class MonoNxCompatTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.app = Path(self.temp.name) / "Wine Devel.app"
        self.target = self.app / ASSEMBLY
        self.target.parent.mkdir(parents=True)
        self.original, self.corrected = fixture()
        self.target.write_bytes(self.original)
        pin = patch.object(package, "MONO_ACCESSIBILITY", (ASSEMBLY, digest(self.original), digest(self.corrected)), create=True)
        pin.start()
        self.addCleanup(pin.stop)

    def test_sets_only_nx_compat_and_records_original_and_corrected_hashes(self):
        result = package.patch_mono_nx_compat(self.app)
        self.assertEqual(self.target.read_bytes(), self.corrected)
        self.assertEqual(result, dict(path=ASSEMBLY, original_sha256=digest(self.original), sha256=digest(self.corrected)))

    def test_already_corrected_assembly_is_accepted_idempotently(self):
        self.target.write_bytes(self.corrected)
        result = package.patch_mono_nx_compat(self.app)
        self.assertEqual(self.target.read_bytes(), self.corrected)
        self.assertEqual(result["original_sha256"], digest(self.original))
        self.assertEqual(result["sha256"], digest(self.corrected))

    def test_unknown_or_malformed_input_is_rejected_without_modification(self):
        for data in (b"", b"not a PE", self.original[:-1], self.original + b"unexpected"):
            with self.subTest(data=data[:8]):
                self.target.write_bytes(data)
                with self.assertRaisesRegex(SystemExit, "Accessibility.*SHA-256"):
                    package.patch_mono_nx_compat(self.app)
                self.assertEqual(self.target.read_bytes(), data)

    def test_missing_assembly_fails_clearly(self):
        self.target.unlink()
        with self.assertRaisesRegex(SystemExit, "Accessibility"):
            package.patch_mono_nx_compat(self.app)

    def test_unexpected_result_hash_is_rejected_before_writing(self):
        with patch.object(package, "MONO_ACCESSIBILITY", (ASSEMBLY, digest(self.original), "0" * 64)):
            with self.assertRaisesRegex(SystemExit, "Accessibility.*SHA-256"):
                package.patch_mono_nx_compat(self.app)
        self.assertEqual(self.target.read_bytes(), self.original)

    def test_mono_runtime_must_be_an_x86_wine_builtin(self):
        build = Path(self.temp.name) / "mono-build"
        build.mkdir()
        target = self.app / RUNTIME
        target.parent.mkdir(parents=True, exist_ok=True)
        target.write_bytes(b"stock mono")
        good = bytearray(256)
        good[:2] = b"MZ"
        good[0x40:0x50] = b"Wine builtin DLL"
        struct.pack_into("<I", good, 0x3c, 0x80)
        good[0x80:0x84] = b"PE\0\0"
        struct.pack_into("<H", good, 0x84, 0x14c)
        x64 = bytearray(good)
        struct.pack_into("<H", x64, 0x84, 0x8664)
        native = bytearray(good)
        native[0x40:0x50] = bytes(16)
        for label, data in (("x64", x64), ("not builtin", native), ("truncated", b"MZ")):
            with self.subTest(label):
                (build / "libmono-2.0-x86.dll").write_bytes(bytes(data))
                with self.assertRaises(SystemExit):
                    package.install_mono_runtime(self.app, build)
                self.assertEqual(target.read_bytes(), b"stock mono")

    def test_packaged_runtime_is_corrected_before_signing_with_matching_provenance(self):
        build = Path(self.temp.name) / "build"
        build.mkdir()
        cpu = bytearray(256)
        cpu[:2] = b"MZ"
        cpu[0x40:0x50] = b"Wine builtin DLL"
        struct.pack_into("<I", cpu, 0x3c, 0x80)
        cpu[0x80:0x84] = b"PE\0\0"
        struct.pack_into("<H", cpu, 0x84, 0x8664)
        for name, data in {"wow64cpu.dll": cpu, "appxmenu.so": b"menu", "wow64cpu.patch": b"patch",
                           "wine-11.18.tar.xz": b"source", "build-wine-clr.sh": b"build",
                           "game_menu.m": b"menu source", "build-macos-menu.sh": b"menu build",
                           "game_menu_test.m": b"menu test"}.items():
            (build / name).write_bytes(data)
        media = {}
        for arch, machine in (("i386-windows", 0x14c), ("x86_64-windows", 0x8664)):
            data = bytearray(cpu)
            struct.pack_into("<H", data, 0x84, machine)
            media[arch] = bytes(data)
            (build / ("mfmediaengine-" + arch + ".dll")).write_bytes(data)
            (build / ("mf-" + arch + ".dll")).write_bytes(data + b"session")
            (build / ("dwrite-" + arch + ".dll")).write_bytes(data + b"text")
        (build / "dwrite.patch").write_bytes(b"text patch")
        (build / "mfmediaengine.patch").write_bytes(b"media patch")
        runtime = bytearray(cpu)
        struct.pack_into("<H", runtime, 0x84, 0x14c)
        runtime = bytes(runtime) + b"patched mono"
        (build / "libmono-2.0-x86.dll").write_bytes(runtime)
        (build / "wine-mono-iinspectable.patch").write_bytes(b"mono patch")
        (build / "wine-mono-source.sha256").write_text("ab" * 32 + "\n")
        base = io.BytesIO()
        with tarfile.open(fileobj=base, mode="w:xz") as archive:
            for name, data in {"Wine Devel.app/" + ASSEMBLY: self.original,
                               "Wine Devel.app/" + RUNTIME: b"stock mono",
                               "Wine Devel.app/Contents/Resources/wine/lib/wine/x86_64-windows/wow64cpu.dll": b"stock",
                               "Wine Devel.app/Contents/Resources/wine/lib/wine/x86_64-unix/appxmenu.so": b"stock menu"}.items():
                info = tarfile.TarInfo(name)
                info.size = len(data)
                archive.addfile(info, io.BytesIO(data))
        base_file = build / "base.tar.xz"
        base_file.write_bytes(base.getvalue())
        signed = []

        def codesign(command, check):
            self.assertTrue(check)
            self.assertEqual(command[0], "codesign")
            self.assertEqual((build / "runtime/Wine Devel.app" / ASSEMBLY).read_bytes(), self.corrected)
            self.assertEqual((build / "runtime/Wine Devel.app" / RUNTIME).read_bytes(), runtime)
            for arch, data in media.items():
                target = build / "runtime/Wine Devel.app/Contents/Resources/wine/lib/wine" / arch / "mfmediaengine.dll"
                self.assertTrue(target.is_file(), "patched media engine must be staged before signing")
                self.assertEqual(target.read_bytes(), data)
                self.assertEqual(target.with_name("mf.dll").read_bytes(), data + b"session")
                self.assertEqual(target.with_name("dwrite.dll").read_bytes(), data + b"text")
            signed.append(command)

        with patch.object(package, "WINE_DEVEL", ("https://example.invalid/pinned.tar.xz", digest(base.getvalue()))), \
             patch.object(sys, "argv", ["package-wine-clr.py", "--build", str(build), "--base-archive", str(base_file)]), \
             patch.object(package.subprocess, "run", side_effect=codesign):
            package.main()
        self.assertEqual(len(signed), 2)
        self.assertIn("--sign", signed[0])
        self.assertIn("--verify", signed[1])
        manifest = json.loads((build / "runtime/wine-clr.json").read_text())
        self.assertEqual(manifest["schema"], 1)
        self.assertEqual(manifest["media_engine"], {
            arch: {"path": "Contents/Resources/wine/lib/wine/" + arch + "/mfmediaengine.dll", "sha256": digest(data)}
            for arch, data in media.items()})
        self.assertEqual(manifest["media_session"], {
            arch: {"path": "Contents/Resources/wine/lib/wine/" + arch + "/mf.dll", "sha256": digest(data + b"session")}
            for arch, data in media.items()})
        self.assertEqual(manifest["directwrite"], {
            arch: {"path": "Contents/Resources/wine/lib/wine/" + arch + "/dwrite.dll", "sha256": digest(data + b"text")}
            for arch, data in media.items()})
        self.assertEqual(manifest["directwrite_patch_sha256"], digest(b"text patch"))
        self.assertEqual(manifest["media_engine_patch_sha256"], digest(b"media patch"))
        self.assertEqual(manifest["mono_nx_compat"], dict(path=ASSEMBLY, original_sha256=digest(self.original), sha256=digest(self.corrected)))
        self.assertEqual(manifest["mono_runtime"], dict(path=RUNTIME, original_sha256=digest(b"stock mono"), sha256=digest(runtime),
                                                        patch_sha256=digest(b"mono patch"), source_sha256="ab" * 32))
        with tarfile.open(build / "appx-portable-wine-clr-macos.tar.xz") as archive:
            self.assertEqual(archive.extractfile("Wine Devel.app/" + ASSEMBLY).read(), self.corrected)
            self.assertEqual(archive.extractfile("Wine Devel.app/" + RUNTIME).read(), runtime)
            self.assertEqual(json.load(archive.extractfile("wine-clr.json")), manifest)
            for arch, data in media.items():
                self.assertEqual(archive.extractfile("Wine Devel.app/Contents/Resources/wine/lib/wine/" + arch + "/mfmediaengine.dll").read(), data)
                self.assertEqual(archive.extractfile("Wine Devel.app/Contents/Resources/wine/lib/wine/" + arch + "/mf.dll").read(), data + b"session")
                self.assertEqual(archive.extractfile("Wine Devel.app/Contents/Resources/wine/lib/wine/" + arch + "/dwrite.dll").read(), data + b"text")
        with tarfile.open(build / "appx-portable-wine-clr-sources.tar.xz") as archive:
            self.assertEqual(archive.extractfile("scripts/package-wine-clr.py").read(), (ROOT / "scripts/package-wine-clr.py").read_bytes())
            self.assertEqual(archive.extractfile("dwrite.patch").read(), b"text patch")
            self.assertEqual(archive.extractfile("mfmediaengine.patch").read(), b"media patch")
            self.assertEqual(archive.extractfile("wine-mono-iinspectable.patch").read(), b"mono patch")
            self.assertEqual(archive.extractfile("scripts/build-wine-mono.sh").read(), (ROOT / "scripts/build-wine-mono.sh").read_bytes())
            self.assertEqual(json.load(archive.extractfile("wine-clr.json")), manifest)


if __name__ == "__main__":
    unittest.main()
