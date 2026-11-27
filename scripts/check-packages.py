"""Inspect locally built distributions without importing or executing their contents."""
from pathlib import Path
import json
import tarfile
import zipfile
import xml.etree.ElementTree as ET


def inspect(root: Path) -> list[dict]:
    results = []
    for package in sorted(root.rglob("*")):
        if package.suffix not in {".nupkg", ".whl"} and not package.name.endswith(".tar.gz"):
            continue
        if zipfile.is_zipfile(package):
            with zipfile.ZipFile(package) as archive:
                files = {name: archive.read(name) for name in archive.namelist() if not name.endswith("/")}
        else:
            with tarfile.open(package, "r:gz") as archive:
                files = {member.name: archive.extractfile(member).read() for member in archive.getmembers() if member.isfile()}
        for name, content in files.items():
            parts = Path(name).parts
            assert ".." not in parts and not Path(name).is_absolute(), f"Unsafe package path: {name}"
            assert not any(part.lower() in {".git", ".venv", "node_modules", "deployment"} for part in parts), name
            assert Path(name).suffix.lower() not in {".pfx", ".p12", ".key", ".pem", ".db", ".sqlite"}, name
            if Path(name).suffix.lower() in {".cs", ".py", ".json", ".xml", ".nuspec", ".md", ".txt", ".toml", ".js"}:
                assert b"-----BEGIN PRIVATE KEY-----" not in content, name
                assert b"-----BEGIN RSA PRIVATE KEY-----" not in content, name
            if name.endswith(".nuspec"):
                document = ET.fromstring(content)
                for dependency in document.iter():
                    if dependency.tag.endswith("dependency"):
                        assert not dependency.attrib.get("id", "").startswith("XTR.Authentication"), name
        results.append({"file": str(package.relative_to(root)), "entries": len(files), "result": "passed"})
    assert results, "No distributions found."
    return results


if __name__ == "__main__":
    workspace = Path(__file__).resolve().parents[1]
    result = inspect(workspace / "artifacts" / "packages")
    destination = workspace / "artifacts" / "package-inspection.json"
    destination.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(f"Inspected {len(result)} distributions; no private-key artifacts or prohibited .NET dependencies found.")
