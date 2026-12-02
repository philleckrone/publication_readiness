# -*- coding: utf-8 -*-
"""Compares the "Phil's tools" section of Publication Readiness with Project Checker's own command line.

    python tests\\compare_phils.py PROJECTDIR [PROJECTDIR...]

For each project it runs the test host's scan (PR_PARATEXT = a fake Paratext folder holding
plugins\\PhilsChecks\\PhilsChecksPlugin.ptxplg) and ProjectChecker.exe --cli for each check, with the
options saved in the project's Settings.xml (the option names come from the checks' OptionDef lines),
counts the findings the section counts (Titles: category missing; Section heads: tagged headings;
the others: all; books left out by the project's saved book choice are dropped, as the scan does)
and prints SAME or DIFF per check. Exit code = number of differences.
The scan and the command line only read the projects.
"""
import io, json, os, re, subprocess, sys, tempfile
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
HOST = os.path.join(HERE, "TestHost", "bin", "Release", "PublicationReadinessTestHost.exe")
PC = os.path.join(ROOT, "Project_Checker", "ProjectChecker", "bin", "Release", "ProjectChecker.exe")
CHECKS_DIR = os.path.join(ROOT, "Project_Checker", "ProjectChecker", "Checks")
IDS = ["toc", "titles", "sections", "qerrors", "nested", "footnotes", "figures", "capverse", "midcap", "quotes", "shortv1", "refnomark"]


def option_names():
    """check id -> option names, from each check's Id and OptionDef lines."""
    out = {}
    for fn in os.listdir(CHECKS_DIR):
        src = io.open(os.path.join(CHECKS_DIR, fn), encoding="utf-8").read()
        m = re.search(r'public override string Id\s*\{\s*get\s*\{\s*return "([a-z0-9]+)"', src) or re.search(r'Id\s*\{\s*get\s*\{\s*return "([a-z0-9]+)"', src)
        if m:
            out[m.group(1)] = re.findall(r'new OptionDef\("([^"]+)"', src)
    return out


def saved(project):
    path = os.path.join(project, "Settings.xml")
    values = {}
    if os.path.exists(path):
        for e in ET.parse(path).getroot():
            values[e.tag] = e.text or ""
    return values


def excluded(project):
    """The project's saved book choice (books left out of publication), as Publication Readiness reads it."""
    path = os.path.join(project, "local", "PublicationReadiness", "settings.xml")
    if not os.path.exists(path):
        return set()
    e = ET.parse(path).getroot().find("ExcludedBooks")
    return set((e.text or "").split()) if e is not None else set()


def empty_books(project):
    """Book codes whose files hold no \\id line (e.g. PET's empty 08RUTPET.SFM): Publication Readiness
    counts such a book as having no text, while Project Checker still lists it by its file name."""
    out = set()
    for fn in os.listdir(project):
        path = os.path.join(project, fn)
        if not fn.upper().endswith(".SFM") or not os.path.isfile(path):
            continue
        head = open(path, "rb").read(200).lstrip(b"\xef\xbb\xbf")
        if not head.startswith(b"\\id"):
            m = re.match(r"^\d*([1-4A-Z]{3})", fn.upper())
            if m:
                out.add(m.group(1))
    return out


def counted(cid, findings):
    if cid == "titles":
        return sum(1 for f in findings if f.get("category") == "missing")
    if cid == "sections":
        return sum(1 for f in findings if f.get("category") == "heading" and "  [" in (f.get("msg") or ""))
    return len(findings)


def main(projects):
    fake = tempfile.mkdtemp(prefix="pr_phils_")
    os.makedirs(os.path.join(fake, "plugins", "PhilsChecks"))
    io.open(os.path.join(fake, "plugins", "PhilsChecks", "PhilsChecksPlugin.ptxplg"), "w").write(u"x")
    env = dict(os.environ, PR_PARATEXT=fake)
    names = option_names()
    diffs = 0
    for project in projects:
        out = subprocess.run([HOST, "scan", project, "en", "--places", "0"], env=env, capture_output=True).stdout.decode("utf-8", "replace")
        section = dict((m.group(1), int(m.group(2))) for m in re.finditer(r"^\s+\w+ cms-([a-z0-9]+) \((\d+)\)", out, re.M))
        failed = re.findall(r"^\s+Warn cms-([a-z0-9]+): (.*)$", out, re.M)
        values = saved(project)
        for cid in IDS:
            opts = dict((n, values[n]) for n in names.get(cid, []) if values.get(n) not in (None, "", "NullValue"))
            fo = os.path.join(fake, "o.json"); fj = os.path.join(fake, "r.json")
            io.open(fo, "w", encoding="utf-8").write(json.dumps(opts, ensure_ascii=False))
            if os.path.exists(fj): os.remove(fj)
            subprocess.run([PC, "--cli", "--project", project, "--check", cid, "--json", fj, "--options", fo], capture_output=True)
            left_out = excluded(project) | empty_books(project)
            want = counted(cid, [f for f in json.load(io.open(fj, encoding="utf-8-sig"))["findings"] if f.get("bookCode") not in left_out]) if os.path.exists(fj) else None
            got = section.get(cid)
            ok = want is not None and got == want
            if not ok: diffs += 1
            print("%s %-10s %-10s section=%s cli=%s%s" % ("SAME" if ok else "DIFF", os.path.basename(project), cid, got, want,
                  "  " + ", ".join("%s=%s" % kv for kv in opts.items()) if opts else ""))
        for cid, msg in failed:
            print("FAILED %s %s: %s" % (os.path.basename(project), cid, msg))
    return diffs


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
