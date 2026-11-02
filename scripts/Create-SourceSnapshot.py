"""Create a source-only upload snapshot; never traverses local artifacts or data."""
import base64
import hashlib
import json
import re
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUTPUT = ROOT / "local-only" / "source-upload"
TOP = (".gitignore", "AGENTS.md", "Directory.Build.props", "global.json", "NuGet.Config", "README.md", "WeChatNotificationAssistant.sln", "design-qa.md")
FOLDERS = ("src", "tests", "scripts", "docs", "third_party", "samples")
SKIP = {"bin", "obj", "packages", "artifacts", "deliverables", "data", "test-data", "local-only", ".git", "__pycache__"}
BLOCKED = {".exe", ".dll", ".obj", ".pdb", ".lib", ".exp", ".zip", ".7z", ".msix", ".msixbundle", ".pfx", ".p12", ".pem", ".key", ".cer", ".bak", ".log", ".pyc"}
EXPERIMENT_DEFAULTS = {"scripts/Test-ConfiguredGroupControl.ps1", "src/MessageAssistant/IdentityValidationWorkspace.xaml", "src/MessageAssistant/ReceiveWorkspace.xaml", "src/MessageAssistant.Receiving/TargetPreviewProfile.cs", "src/NativeGroupReceiver/NativeProfile.h", "src/NativeIdentityProbe/Program.cs"}

def oid(kind, data):
    return hashlib.sha1(kind.encode() + b" " + str(len(data)).encode() + b"\0" + data).hexdigest()

def main():
    files = [ROOT / name for name in TOP]
    for folder in FOLDERS:
        for path in (ROOT / folder).rglob("*"):
            if path.is_symlink():
                raise RuntimeError("Symlinks are not included in the source snapshot")
            if path.is_file() and not SKIP.intersection(path.relative_to(ROOT).parts):
                files.append(path)
    elements, binaries, inventory = [], [], []
    hierarchy = {}
    for path in sorted(files):
        relative = path.relative_to(ROOT).as_posix()
        if path.suffix.lower() in BLOCKED or ".db" in path.name.lower():
            continue
        data = path.read_bytes()
        # Export old single-group experiments with a synthetic default. Keep
        # machine-specific live diagnostic targets out of shared source; the
        # configured production receiver uses the selected group's real grant.
        if relative in EXPERIMENT_DEFAULTS:
            data = re.sub(rb"(?<![A-Za-z0-9_])[1-9][0-9]{9,15}@chatroom", b"10000000000@chatroom", data)
        if len(data) > 2 * 1024 * 1024:
            raise RuntimeError(f"Unexpected large source file: {relative}")
        sha = oid("blob", data)
        entry = {"path": relative, "mode": "100644", "type": "blob"}
        try:
            content = data.decode("utf-8")
            if "\x00" in content:
                raise UnicodeError()
            entry["content"] = content
        except UnicodeError:
            if path.suffix.lower() != ".png":
                raise RuntimeError(f"Unexpected binary file: {relative}")
            binaries.append({"path": relative, "content": base64.b64encode(data).decode(), "sha": sha})
            entry["sha"] = sha
        elements.append(entry)
        inventory.append({"path": relative, "bytes": len(data), "gitBlobSha": sha})
        parent = hierarchy
        parts = relative.split("/")
        for part in parts[:-1]:
            parent = parent.setdefault(part, {})
        parent[parts[-1]] = sha
    def tree_sha(node):
        result = bytearray()
        for name, value in sorted(node.items(), key=lambda item: (item[0] + ("/" if isinstance(item[1], dict) else "")).encode()):
            is_tree = isinstance(value, dict)
            result.extend(("40000" if is_tree else "100644").encode() + b" " + name.encode() + b"\0")
            result.extend(bytes.fromhex(tree_sha(value) if is_tree else value))
        return oid("tree", result)
    OUTPUT.mkdir(parents=True, exist_ok=True)
    snapshot = {"elements": elements, "binaries": binaries, "inventory": inventory, "expectedTreeSha": tree_sha(hierarchy)}
    (OUTPUT / "snapshot.json").write_text(json.dumps(snapshot, ensure_ascii=True, separators=(",", ":")), encoding="ascii")
    print(json.dumps({"files": len(elements), "bytes": sum(x["bytes"] for x in inventory), "binaryAssets": len(binaries), "expectedTreeSha": snapshot["expectedTreeSha"], "snapshot": str(OUTPUT / "snapshot.json")}))

if __name__ == "__main__":
    main()
