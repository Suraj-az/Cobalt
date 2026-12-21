"""Collect the source of the FFmpeg build that Cobalt's installer contains, and of every library built into it.

    python -I tools/collect-sources.py <work folder> <output.zip>

The build scripts pin each library to a commit. This reads those pins as text, fetches the same commits and packs one
archive per library. It never runs anything it downloads. Needs git. Finished archives are kept, so a run can be resumed.
"""
import base64, concurrent.futures as cf, configparser, hashlib, io, lzma, os, re, subprocess, sys, tarfile, tomllib
import urllib.parse, urllib.request, xml.etree.ElementTree as ET, zipfile

BUILD = "autobuild-2026-11-30-12-45"
SCRIPTS = ("https://github.com/BtbN/FFmpeg-Builds.git", "c749f2e6531ef8ff4b83c5babe7af739d5243aa6")
FFMPEG = ("https://github.com/FFmpeg/FFmpeg.git", "b19b76de55")          # release/9.1, from the archive name
# Not part of a win64 gpl-shared 9.1 build: Linux only, non-free, or switched off by the scripts.
SKIP = {"10-xorg-macros", "45-pulseaudio", "50-fdk-aac", "50-whisper", "50-zvbi", "30-libpciaccess", "40-libdrm"}
# openssl's submodules are test suites only, so they are left out.
SUBMODULES = {"50-libplacebo": "", "50-zimg": "", "40-mbedtls": "", "10-glib": "",
              "40-nghttp3": "lib/sfparse", "50-libjxl": "third_party/highway"}

DROP = "amf/Thirdparty/"                                                      # the build deletes it before it starts

work, out = os.path.abspath(sys.argv[1]), os.path.abspath(sys.argv[2])
os.makedirs(work + "/git", exist_ok=True); os.makedirs(work + "/tar", exist_ok=True)

def git(*a, cwd=None):
    env = dict(os.environ, GIT_TERMINAL_PROMPT="0", GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=os.devnull)
    p = subprocess.run(["git", *a], cwd=cwd, env=env, capture_output=True)
    if p.returncode: raise RuntimeError(f"git {' '.join(a)}: {p.stderr.decode(errors='replace')[-400:]}")
    return p.stdout

def fetch(url, sha256=None, auth=None):
    req = urllib.request.Request(url, headers={"User-Agent": "collect-sources"})
    if auth: req.add_header("Authorization", auth)
    for n in range(4):
        try:
            with urllib.request.urlopen(req, timeout=60) as r: data = r.read()
            break
        except Exception:
            if n == 3: raise
    if sha256 and hashlib.sha256(data).hexdigest() != sha256.lower(): raise RuntimeError("Unexpected digest: " + url)
    return data

def clone(url, ref):
    """A bare repository with just that commit. Returns its folder and the full commit."""
    d = os.path.join(work, "git", hashlib.sha1(f"{url} {ref}".encode()).hexdigest()[:16])
    if not os.path.exists(d + "/done"):
        git("init", "-q", "--bare", d)
        if re.fullmatch(r"[0-9a-f]{7,39}", ref):                            # a short commit needs the history
            git("fetch", "-q", "--filter=blob:none", url, "+refs/heads/release/9.1:refs/heads/x", cwd=d)
            ref = git("rev-parse", ref + "^{commit}", cwd=d).decode().strip()
        try: git("fetch", "-q", "--depth=1", url, ref, cwd=d)
        except RuntimeError:                                                 # server refuses single commits
            git("fetch", "-q", url, "+refs/heads/*:refs/heads/*", "+refs/tags/*:refs/tags/*", cwd=d)
        sha = git("rev-parse", (ref if re.fullmatch(r"[0-9a-f]{40}", ref) else "FETCH_HEAD") + "^{commit}", cwd=d).decode().strip()
        # Keep files that projects leave out of their own archives, byte for byte.
        with open(d + "/info/attributes", "w") as f: f.write("* -export-ignore -export-subst -text -eol -ident -filter -working-tree-encoding\n")
        with open(d + "/done", "w") as f: f.write(sha)
    return d, open(d + "/done").read()

def show(d, sha, path): return git("show", f"{sha}:{path}", cwd=d).decode("utf8", "replace")

def add_repo(tar, notes, url, ref, prefix, subs=None):
    d, sha = clone(url, ref)
    notes.append(f"{prefix}  {url}  {sha}")
    whole = f"{d}/{hashlib.sha1(prefix.encode()).hexdigest()[:8]}.tar"           # on disk, since some are several hundred MB
    git("archive", "--format=tar", f"--prefix={prefix}/", "-o", whole, sha, cwd=d)
    with tarfile.open(whole) as src:
        for m in src:
            src.members = []
            if m.name.startswith(DROP): continue
            tar.addfile(m, src.extractfile(m) if m.isreg() else None)
    os.remove(whole)
    if subs is not None:
        links = {l.split("\t")[1]: l.split()[2] for l in git("ls-tree", "-r", sha, cwd=d).decode().splitlines() if l.startswith("160000")}
        if links:
            ini = configparser.ConfigParser(strict=False, interpolation=None)
            ini.read_string("\n".join(l.strip() for l in show(d, sha, ".gitmodules").splitlines()))
            urls = {ini[s]["path"]: ini[s]["url"] for s in ini.sections()}
            for path, commit in links.items():
                if subs and path != subs: continue
                u = urls[path]
                if u.startswith("."): u = urllib.parse.urljoin(url.rstrip("/") + "/", u)
                add_repo(tar, notes, u, commit, f"{prefix}/{path}", "")
    return d, sha

def add_file(tar, name, data):
    m = tarfile.TarInfo(name); m.size = len(data); m.mode = 0o644
    tar.addfile(m, io.BytesIO(data))

def add_crates(tar, notes, d, sha, prefix):
    for p in tomllib.loads(show(d, sha, "Cargo.lock"))["package"]:
        if not p.get("source"): continue
        n, v = p["name"], p["version"]
        if not p["source"].startswith("registry+"): raise RuntimeError(f"Crate {n} is not from the registry: {p['source']}")
        add_file(tar, f"{prefix}/crates/{n}-{v}.crate", fetch(f"https://static.crates.io/crates/{n}/{n}-{v}.crate", p["checksum"]))
        notes.append(f"{prefix}/crates/{n}-{v}.crate  crates.io  sha256:{p['checksum']}")

def undelta(d):
    """The text of a new file from Subversion's svndiff format, version 0."""
    if d[:4] != b"SVN\0": raise RuntimeError("Unknown svndiff version")
    i, out = 4, bytearray()
    def num(b, i):
        n = 0
        while True:
            n = n << 7 | b[i] & 127; i += 1
            if not b[i - 1] & 128: return n, i
    while i < len(d):
        head = []
        for _ in range(5): n, i = num(d, i); head.append(n)
        ops, new = d[i:i + head[3]], d[i + head[3]:i + head[3] + head[4]]; i += head[3] + head[4]
        k = pos = 0; view = bytearray()
        while k < len(ops):
            kind, size = ops[k] >> 6, ops[k] & 63; k += 1
            if not size: size, k = num(ops, k)
            if kind == 2: view += new[pos:pos + size]; pos += size
            elif kind == 1:
                at, k = num(ops, k)
                for j in range(size): view.append(view[at + j])
            else: raise RuntimeError("A new file can't copy from an old one")
        out += view
    return bytes(out)

def add_svn(tar, notes, root, path, rev, prefix, auth=None):
    """The whole folder in one request, as an svn client asks for it. Every file is checked against its MD5."""
    ask = (f'<S:update-report xmlns:S="svn:" send-all="true"><S:src-path>{root}/{path}</S:src-path><S:target-revision>{rev}</S:target-revision>'
           f'<S:depth>infinity</S:depth><S:entry rev="{rev}" start-empty="true"></S:entry></S:update-report>')
    req = urllib.request.Request(root + "/!svn/vcc/default", ask.encode(), {"Content-Type": "text/xml", "User-Agent": "collect-sources"}, method="REPORT")
    if auth: req.add_header("Authorization", auth)
    with urllib.request.urlopen(req, timeout=300) as r: tree = ET.fromstring(r.read())
    S, V = "{svn:}", "{http://subversion.tigris.org/xmlns/dav/}"; count = 0
    def walk(node, at):
        nonlocal count
        for x in node:
            if x.tag == S + "add-directory": walk(x, f"{at}/{x.get('name')}")
            elif x.tag == S + "add-file":
                delta = x.find(S + "txdelta"); data = undelta(base64.b64decode(delta.text)) if delta is not None and delta.text else b""
                if hashlib.md5(data).hexdigest() != x.find(f"{S}prop/{V}md5-checksum").text: raise RuntimeError(f"{at}/{x.get('name')}: wrong checksum")
                add_file(tar, f"{at}/{x.get('name')}", data); count += 1
    walk(tree.find(S + "open-directory"), prefix)
    if count < 50: raise RuntimeError(f"{root}: only {count} files")
    notes.append(f"{prefix}  {root}/{path}  r{rev}  ({count} files)")

def collect(name, text):
    done = f"{work}/tar/{name}.tar.xz"
    if os.path.exists(done + ".txt"): return name, open(done + ".txt", encoding="utf8").read().splitlines()
    v = dict(re.findall(r'^(SCRIPT_\w+)="?([^"\n]*)"?', text, re.M)); notes = []; short = name.split("-", 1)[1]
    with lzma.open(done + ".tmp", "wb", preset=6) as raw, tarfile.open(fileobj=raw, mode="w|", format=tarfile.PAX_FORMAT) as tar:
        if name == "50-libmp3lame": add_svn(tar, notes, "https://svn.code.sf.net/p/lame/svn", "trunk/lame", v["SCRIPT_REV"], "lame")
        elif name == "50-xvid":                                               # the public anonymous login from the build script
            add_svn(tar, notes, "http://svn.xvid.org", "trunk/xvidcore", v["SCRIPT_REV"], "xvidcore", "Basic YW5vbnltb3VzOg==")
        else:
            url = v.get("SCRIPT_MIRROR", v["SCRIPT_REPO"]).replace("git://git.git.savannah.gnu.org/", "https://git.savannah.gnu.org/git/")
            d, sha = add_repo(tar, notes, url, v["SCRIPT_COMMIT"], short, SUBMODULES.get(name))
            for n in "23":
                if "SCRIPT_REPO" + n in v:
                    sub = v["SCRIPT_REPO" + n].rstrip("/").split("/")[-1].removesuffix(".git")
                    add_repo(tar, notes, v.get("SCRIPT_MIRROR" + n, v["SCRIPT_REPO" + n]), v["SCRIPT_COMMIT" + n], f"{short}/{sub}" if n == "2" else f"{short}/{sub}-{n}")
            if name in ("50-rav1e", "99-librsvg"): add_crates(tar, notes, d, sha, short)
            if name == "50-shaderc":
                deps = show(d, sha, "DEPS"); vars_ = dict(re.findall(r"'(\w+)'\s*:\s*'([^']+)'", deps.split("deps = {")[0]))
                found = re.findall(r"'(third_party/[^']+)'\s*:((?:Var\('\w+'\)|'[^']*'|[\s+])+),", deps)
                if len(found) < 5: raise RuntimeError("shaderc DEPS")
                for path, expr in found:
                    full = "".join(vars_[a] if a else b for a, b in re.findall(r"Var\('(\w+)'\)|'([^']*)'", expr))
                    u, c = full.rsplit("@", 1); add_repo(tar, notes, u, c, f"{short}/{path}")
            if name == "50-libopus":
                h = re.search(r"download_model\.sh\s+\"?([0-9a-f]{64})", show(d, sha, "autogen.sh")).group(1)
                add_file(tar, f"{short}/opus_data-{h}.tar.gz", fetch(f"https://media.xiph.org/opus/models/opus_data-{h}.tar.gz", h)); notes.append(f"{short}/opus_data  media.xiph.org  sha256:{h}")
            if name == "10-glib":
                ini = configparser.ConfigParser(interpolation=None); ini.read_string(show(d, sha, "subprojects/proxy-libintl.wrap")); w = ini[ini.sections()[0]]
                if "source_url" in w: add_file(tar, f"{short}/subprojects/{w['source_filename']}", fetch(w["source_url"], w["source_hash"])); notes.append(f"{short}/proxy-libintl  {w['source_url']}  sha256:{w['source_hash']}")
                else: add_repo(tar, notes, w["url"], w["revision"], f"{short}/subprojects/proxy-libintl")
    os.replace(done + ".tmp", done)
    with open(done + ".txt", "w", encoding="utf8") as f: f.write("\n".join(notes))
    return name, notes

d, sha = clone(*SCRIPTS)
jobs = {"00-ffmpeg": f'SCRIPT_REPO="{FFMPEG[0]}"\nSCRIPT_COMMIT="{FFMPEG[1]}"', "00-build-scripts": f'SCRIPT_REPO="{SCRIPTS[0]}"\nSCRIPT_COMMIT="{SCRIPTS[1]}"'}
for path in git("ls-tree", "-r", "--name-only", sha, "scripts.d", cwd=d).decode().split():
    name = path.split("/")[-1].removesuffix(".sh"); text = show(d, sha, path)
    if "/45-x11/" in path or name in SKIP or not re.search("^SCRIPT_REPO=", text, re.M): continue
    if path.endswith("50-freetype.sh"): continue                             # the same commit as 25-freetype
    jobs[name] = text
notes, failed = {}, []
with cf.ThreadPoolExecutor(4) as pool:
    runs = {pool.submit(collect, n, t): n for n, t in jobs.items()}
    for f in cf.as_completed(runs):
        try: n, notes[n] = f.result(); print("ok ", n, os.path.getsize(f"{work}/tar/{n}.tar.xz") >> 10, "KB", flush=True)
        except Exception as ex: failed.append(runs[f]); print("FAILED", runs[f], repr(ex)[:500], flush=True)
if failed: sys.exit(f"{len(failed)} of {len(jobs)} failed: {', '.join(sorted(failed))}")

readme = f"""Source of the FFmpeg programs in Cobalt's installer
====================================================

The installer contains unmodified files from this build:
https://github.com/BtbN/FFmpeg-Builds/releases/tag/{BUILD}
ffmpeg-n9.1-7-gb19b76de55-win64-gpl-shared-9.1.zip

This ZIP has the source of FFmpeg and of each library built into it, at the exact versions used, with the build scripts
and patches. Every .tar.xz is one library. The number in front is the build order.

To build it again, use 00-build-scripts on Linux with Docker:
    ./makeimage.sh win64 gpl-shared 9.1
    ./build.sh win64 gpl-shared 9.1
The scripts fetch these same versions themselves. patches/ and scripts.d/ show what is changed and how each is configured.
The compiler's own runtime (GCC, Rust) is not included. Neither are openssl's test suites and the Thirdparty folder of AMF,
which the build deletes before it starts.

Each library has its own license inside its archive. FFmpeg in this configuration is under the GNU GPL, version 3 or later.

Contents
--------
"""
with zipfile.ZipFile(out + ".tmp", "w", zipfile.ZIP_STORED) as z:
    lines = []
    for n in sorted(jobs):
        p = f"{work}/tar/{n}.tar.xz"; lines += [f"\n{n}.tar.xz  sha256:{hashlib.file_digest(open(p, 'rb'), 'sha256').hexdigest()}"] + ["  " + x for x in notes[n]]
        z.write(p, n + ".tar.xz")
    z.writestr("README.txt", readme + "\n".join(lines) + "\n")
os.replace(out + ".tmp", out)
print(f"{len(jobs)} archives, {os.path.getsize(out) / 1e6:.0f} MB, sha256 {hashlib.file_digest(open(out, 'rb'), 'sha256').hexdigest()}")
