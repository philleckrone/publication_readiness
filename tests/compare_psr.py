# -*- coding: utf-8 -*-
"""Compares step 13's "Valid letters not in the language settings" row with the Project Settings Report.

    python tests\\compare_psr.py PROJECTDIR [PROJECTDIR...]

For each project: the Project Settings test host's report (EN) gives the row
"ValidCharacters-notInLanguageSettings" (its chips = letters used in the text but missing from sil:simple);
the Publication Readiness test host's scan (PR_PARATEXT = a fake Paratext folder with the Project Settings
plugin; PR_BOOKS = every book, so a saved book choice does not narrow it) gives finding psrletters.
Prints SAME or DIFF per project; exit code = number of differences. Both only read the projects.
"""
import io, os, re, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.normpath(os.path.join(HERE, "..", ".."))
HOST = os.path.join(HERE, "TestHost", "bin", "Release", "PublicationReadinessTestHost.exe")
PS = os.path.join(ROOT, "Project_Settings", "tests", "TestHost", "bin", "Release", "ProjectSettingsTestHost.exe")
CODES = ("GEN EXO LEV NUM DEU JOS JDG RUT 1SA 2SA 1KI 2KI 1CH 2CH EZR NEH EST JOB PSA PRO ECC SNG ISA JER LAM EZK DAN HOS "
         "JOL AMO OBA JON MIC NAM HAB ZEP HAG ZEC MAL MAT MRK LUK JHN ACT ROM 1CO 2CO GAL EPH PHP COL 1TH 2TH 1TI 2TI TIT "
         "PHM HEB JAS 1PE 2PE 1JN 2JN 3JN JUD REV TOB JDT ESG WIS SIR BAR LJE S3Y SUS BEL 1MA 2MA 3MA 4MA 1ES 2ES MAN PS2 "
         "ODA PSS JSA JDB TBS SST DNT BLT XXA XXB XXC XXD XXE XXF XXG FRT BAK OTH 3ES EZA 5EZ 6EZ INT CNC GLO TDX NDX DAG "
         "PS3 2BA LBA JUB ENO 1MQ 2MQ 3MQ REP 4BA LAO")


def main(projects):
    fake = tempfile.mkdtemp(prefix="pr_psr_")
    os.makedirs(os.path.join(fake, "plugins", "ProjectSettings"))
    io.open(os.path.join(fake, "plugins", "ProjectSettings", "ProjectSettingsPlugin.ptxplg"), "w").write(u"x")
    env = dict(os.environ, PR_PARATEXT=fake, PR_BOOKS=CODES)
    diffs = 0
    for project in projects:
        html = os.path.join(fake, "r.html")
        if os.path.exists(html): os.remove(html)
        subprocess.run([PS, "report", project, html, "en"], capture_output=True)
        want = None
        if os.path.exists(html):
            h = io.open(html, encoding="utf-8").read()
            i = h.find("notInLanguageSettings")
            if i >= 0:
                row = h[i:h.find("</tr>", i)]
                want = len(re.findall(r'<span class="chip[^"]*"[^>]*>', row))
        out = subprocess.run([HOST, "scan", project, "en", "--places", "0"], env=env, capture_output=True).stdout.decode("utf-8", "replace")
        m = re.search(r"^\s+(\w+) psrletters(?: \((\d+)\))?:", out, re.M)
        got = None if not m else (int(m.group(2)) if m.group(2) else None)
        ok = got == want or (want is None and got in (None, 0)) or (want == 0 and got is None)
        if not ok: diffs += 1
        print("%s %-12s readiness=%s report=%s" % ("SAME" if ok else "DIFF", os.path.basename(project), got, want))
    return diffs


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
