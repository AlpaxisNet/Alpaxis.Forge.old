"""Writes the signed update.json for a release's builds and checks it against the public key the program carries."""
import base64, hashlib, json, os, re, subprocess, sys, tempfile

root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
version, key, folder = sys.argv[1:4]
changes = next((entry["changes"] for entry in json.load(open(os.path.join(root, "src/Alpaxis.Forge.Assets/data/changelog.json"), encoding="utf-8")) if entry["version"] == version), None)
if changes is None:
    sys.exit("changelog.json has no entry for " + version)
pem = re.search(r'"(-----BEGIN PUBLIC KEY-----[^"]*)"', open(os.path.join(root, "src/Alpaxis.Forge.Desktop/Updater.cs"), encoding="utf-8").read()).group(1).replace("\\n", "\n") + "\n"
with tempfile.TemporaryDirectory() as temp:
    public = os.path.join(temp, "public.pem")
    open(public, "w").write(pem)
    files = {}
    for platform, name in (("windows-x64", "AlpaxisForge.exe"), ("linux-x64", "AlpaxisForge")):
        data = open(os.path.join(folder, name), "rb").read()
        digest = hashlib.sha256(data).hexdigest()
        message = os.path.join(temp, "message")
        open(message, "wb").write(("%s\n%s\n%s" % (version, name, digest)).encode())
        signature = subprocess.run(["openssl", "dgst", "-sha256", "-sign", key, message], check=True, capture_output=True).stdout
        open(os.path.join(temp, "signature"), "wb").write(signature)
        subprocess.run(["openssl", "dgst", "-sha256", "-verify", public, "-signature", os.path.join(temp, "signature"), message], check=True, capture_output=True)
        files[platform] = {"name": name, "size": len(data), "sha256": digest, "signature": base64.b64encode(signature).decode()}
json.dump({"version": version, "notes": changes, "files": files}, open(os.path.join(folder, "update.json"), "w", encoding="utf-8"), ensure_ascii=False, indent=2)
