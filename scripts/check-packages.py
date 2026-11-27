"""Inspect locally built distributions without importing or executing their contents."""
from pathlib import Path
import json
import tarfile
import zipfile
import xml.etree.ElementTree as ET
from email.parser import BytesParser


NUGET_PACKAGES = {
    "XTR.Identity.Core", "XTR.Identity.Desktop",
    "XTR.Identity.BlazorServer", "XTR.Identity.BlazorWebAssembly",
}
REPOSITORY = "https://github.com/XTR-Value-Services/XTR-Identity-SDK"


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
            assert "customer_authentication" not in name.lower(), name
            assert not Path(name).name.startswith("Customer.Authentication."), name
            if Path(name).suffix.lower() in {".cs", ".py", ".json", ".xml", ".nuspec", ".md", ".txt", ".toml", ".js"}:
                assert b"-----BEGIN PRIVATE KEY-----" not in content, name
                assert b"-----BEGIN RSA PRIVATE KEY-----" not in content, name
            if name.endswith(".nuspec"):
                document = ET.fromstring(content)
                metadata = {element.tag.rsplit("}", 1)[-1]: element for element in document.iter()}
                assert metadata["id"].text in NUGET_PACKAGES, name
                assert metadata["projectUrl"].text == REPOSITORY, name
                assert metadata["repository"].attrib["url"] == REPOSITORY, name
                for dependency in document.iter():
                    if dependency.tag.endswith("dependency"):
                        assert not dependency.attrib.get("id", "").startswith("XTR.Authentication"), name
                        assert not dependency.attrib.get("id", "").startswith("Customer.Authentication"), name
            if name.endswith(("/METADATA", "/PKG-INFO")):
                metadata = BytesParser().parsebytes(content)
                assert metadata["Name"] == "xtr-identity", name
                assert any(REPOSITORY in value for value in metadata.get_all("Project-URL", [])), name
        results.append({"file": str(package.relative_to(root)), "entries": len(files), "result": "passed"})
    assert results, "No distributions found."
    return results


if __name__ == "__main__":
    workspace = Path(__file__).resolve().parents[1]
    result = inspect(workspace / "artifacts" / "packages")
    assert len(result) == 6, "Expected four NuGet packages, one wheel, and one source distribution."
    destination = workspace / "artifacts" / "package-inspection.json"
    destination.write_text(json.dumps(result, indent=2) + "\n", encoding="utf-8")
    print(f"Inspected {len(result)} distributions; no private-key artifacts or prohibited .NET dependencies found.")
