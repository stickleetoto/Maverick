#!/usr/bin/env python3
"""Generate Maverick's runtime F-16 NESC tables from NASA's DAVE-ML F-16 model files.

Standard library only (xml.etree, hashlib). Reads F16_aero.dml, F16_prop.dml and F16_inertia.dml
from the NESC F-16 package (NASA/TM-2015-218675 check-case models, ANSI/AIAA S-119 DAVE-ML 2.0),
verifies each file's SHA-256 against the values pinned below, and REFUSES to run on any other
file. It never substitutes a different dataset and never edits a number.

Usage (from the repository root):
    python -I Tools/nasa_6dof/extract_nesc_f16_tables.py \
        --dml-dir "<...>/F16_package/F16_S119_source" \
        --out Assets/MaverickFresh/Scripts/FlightDynamics/F16Nesc/MavF16NescTables.cs

What is written (one C# file, runtime code, no UNITY_EDITOR guard):
  * the source SHA-256 values;
  * every breakpoint set (ALPHA1, BETA1, BETA2, DE1, MACH_PTS, ALT_PTS) exactly as published;
  * every gridded aerodynamic table (18) and the three thrust tables (T_IDLE, T_MIL, T_MAX), flattened
    in DAVE-ML order (the LAST breakpoint of each table varies fastest), with the breakpoint order
    of each table written next to it and cross-checked against the function's independent-variable
    order;
  * the constants the model uses: reference geometry, the degree constant rtd (the file divides 180
    by 3.14159265, NOT by pi - reproduced exactly), MIL_PWR, the mass and inertia values and the CG
    reference.

Provenance of the data (stated in the generated header): NASA NESC F-16 S-119 model (Bruce Jackson,
NASA LaRC), "based on Morelli's adaptation of Stevens and Lewis' F-16 example", described in Garza &
Morelli NASA/TM-2003-212145; ultimately NASA TP-1538 (Nguyen et al., 1979) wind-tunnel data. NTRS
terms for the report: work of the US Government, public use permitted. See
Docs/Validation/NASA/R2_RESEARCH/R2_DF_LINEAGE.md.
"""
import argparse
import hashlib
import os
import re
import sys
import xml.etree.ElementTree as ET

# The same three values R1 pins in Validation/MavNasaF16StaticAeroValidation.cs (cross-checked at run time).
PINNED_SHA256 = {
    "F16_aero.dml": "82796577b989b5f3becb7d13430ff6c619b3ecd2e642a6427b743658fb177e51",
    "F16_prop.dml": "e5fd7772e5c05cdac666c94febbe4cb50139418b26045affd92dbd198f2215c6",
    "F16_inertia.dml": "e11d4eba5b158d24db7034bd85682ad0b896dd2f3172f007ca3d6d6d4e693c4a",
}

AERO_TABLES = [
    # (C# name, griddedTableDef name, expected breakpoint ids in DAVE-ML order)
    ("Cx", "CX_table", ["DE1", "ALPHA1"]),
    ("Cz0", "CZ0_table", ["ALPHA1"]),
    ("Cm0", "Cm0_table", ["DE1", "ALPHA1"]),
    ("Cl0Abs", "Cl0_table", ["BETA1", "ALPHA1"]),
    ("Cn0Abs", "Cn0_table", ["BETA1", "ALPHA1"]),
    ("Cxq", "CXq_table", ["ALPHA1"]),
    ("Cyr", "CYr_table", ["ALPHA1"]),
    ("Cyp", "CYp_table", ["ALPHA1"]),
    ("Czq", "CZq_table", ["ALPHA1"]),
    ("Clr", "Clr_table", ["ALPHA1"]),
    ("Clp", "Clp_table", ["ALPHA1"]),
    ("Cmq", "Cmq_table", ["ALPHA1"]),
    ("Cnr", "Cnr_table", ["ALPHA1"]),
    ("Cnp", "Cnp_table", ["ALPHA1"]),
    ("Dlda", "dlda_table", ["BETA2", "ALPHA1"]),
    ("Dldr", "dldr_table", ["BETA2", "ALPHA1"]),
    ("Dnda", "dnda_table", ["BETA2", "ALPHA1"]),
    ("Dndr", "dndr_table", ["BETA2", "ALPHA1"]),
]

THRUST_TABLES = [
    ("TIdle", "T_IDLE table", ["MACH_PTS", "ALT_PTS"]),
    ("TMil", "T_MIL table", ["MACH_PTS", "ALT_PTS"]),
    ("TMax", "T_MAX table", ["MACH_PTS", "ALT_PTS"]),
]

BREAKPOINTS = [
    ("Alpha1Deg", "ALPHA1"),
    ("Beta1AbsDeg", "BETA1"),
    ("Beta2Deg", "BETA2"),
    ("De1Deg", "DE1"),
    ("MachPts", "MACH_PTS"),
    ("AltPtsFt", "ALT_PTS"),
]


def sha256_of(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def nums(text):
    return [float(x) for x in re.split(r"[,\s]+", text.strip()) if x]


def cross_check_with_r1_suite(repo_root):
    """The pins here must equal the ones the R1 static-aero suite uses; refuse if they ever diverge."""
    path = os.path.join(repo_root, "Assets", "MaverickFresh", "Scripts", "FlightDynamics", "Validation",
                        "MavNasaF16StaticAeroValidation.cs")
    text = open(path, encoding="utf-8").read()
    for fname, value in PINNED_SHA256.items():
        if ('"' + value + '"') not in text:
            sys.exit("pinned %s SHA-256 is not the value the R1 suite pins (%s)" % (fname, path))


class Dml:
    def __init__(self, path):
        self.root = ET.parse(path).getroot()
        self.ns = "{" + self.root.tag.split("}")[0].strip("{") + "}"

    def iter(self, tag):
        return self.root.iter(self.ns + tag)

    def breakpoints(self):
        return {b.get("bpID"): nums(b.find(self.ns + "bpVals").text) for b in self.iter("breakpointDef")}

    def tables(self):
        out = {}
        for g in self.iter("griddedTableDef"):
            refs = [r.get("bpID") for r in g.find(self.ns + "breakpointRefs")]
            out[g.get("name")] = (g.get("gtID"), refs, nums(g.find(self.ns + "dataTable").text))
        return out

    def functions(self):
        out = {}
        for f in self.iter("function"):
            ins = [i.get("varID") for i in f.iter(self.ns + "independentVarRef")]
            extrap = [i.get("extrapolate") for i in f.iter(self.ns + "independentVarRef")]
            ref = f.find(".//" + self.ns + "griddedTableRef")
            gdef = f.find(".//" + self.ns + "griddedTableDef")
            gtid = ref.get("gtID") if ref is not None else gdef.get("gtID")
            out[gtid] = (f.get("name"), ins, extrap)
        return out

    def initial_value(self, var_id):
        for v in self.iter("variableDef"):
            if v.get("varID") == var_id:
                return float(v.get("initialValue"))
        sys.exit("variable not found: " + var_id)


VAR_FOR_BP = {"ALPHA1": "alpha", "BETA1": "absbeta", "BETA2": "beta", "DE1": "el",
              "MACH_PTS": "RMACH", "ALT_PTS": "ALT"}


def check_function_order(dml, tables, name, expected_bps):
    gtid, refs, data = tables[name]
    if refs != expected_bps:
        sys.exit("%s breakpoint order %s, expected %s" % (name, refs, expected_bps))
    fname, ins, extrap = dml.functions()[gtid]
    if ins != [VAR_FOR_BP[b] for b in refs]:
        sys.exit("%s function inputs %s do not follow table order %s" % (name, ins, refs))
    if any(e != "neither" for e in extrap):
        sys.exit("%s: extrapolate is not 'neither' on every input (%s)" % (name, extrap))
    return data


def cs_array(values, per_line=8):
    lines = []
    for i in range(0, len(values), per_line):
        lines.append("            " + ", ".join(repr(float(v)) for v in values[i:i + per_line]) + ",")
    return "\n".join(lines)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--dml-dir", required=True)
    ap.add_argument("--out", required=True)
    args = ap.parse_args()

    repo_root = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
    cross_check_with_r1_suite(repo_root)
    pinned = dict(PINNED_SHA256)

    for fname, expected in pinned.items():
        actual = sha256_of(os.path.join(args.dml_dir, fname))
        if actual != expected:
            sys.exit("REFUSED: %s SHA-256 %s != pinned %s" % (fname, actual, expected))

    aero = Dml(os.path.join(args.dml_dir, "F16_aero.dml"))
    prop = Dml(os.path.join(args.dml_dir, "F16_prop.dml"))
    inertia = Dml(os.path.join(args.dml_dir, "F16_inertia.dml"))

    bps = dict(aero.breakpoints())
    bps.update(prop.breakpoints())
    atables = aero.tables()
    ptables = prop.tables()

    # The degree constant: verify the file still divides 180 by 3.14159265 (not pi).
    rtd_ok = False
    for v in aero.iter("variableDef"):
        if v.get("varID") == "rtd":
            cns = [c.text.strip() for c in v.iter("{http://www.w3.org/1998/Math/MathML}cn")]
            rtd_ok = cns == ["180.", "3.14159265"]
    if not rtd_ok:
        sys.exit("rtd is not 180./3.14159265 in F16_aero.dml")

    consts = {
        "CbarFt": aero.initial_value("cbar"),
        "BspanFt": aero.initial_value("bspan"),
        "SrefFt2": aero.initial_value("sref"),
        "MilPwr": prop.initial_value("MIL_PWR"),
        "MassSlug": inertia.initial_value("XMASS"),
        "IxxSlugFt2": inertia.initial_value("XIXX"),
        "IyySlugFt2": inertia.initial_value("XIYY"),
        "IzzSlugFt2": inertia.initial_value("XIZZ"),
        "IzxSlugFt2": inertia.initial_value("XIZX"),
        "IxySlugFt2": inertia.initial_value("XIXY"),
        "IyzSlugFt2": inertia.initial_value("XIYZ"),
        "MomentReferencePercentMac": inertia.initial_value("CG_PCT_MAC"),
    }

    out = []
    out.append("// <auto-generated>")
    out.append("// GENERATED by Tools/nasa_6dof/extract_nesc_f16_tables.py - DO NOT EDIT BY HAND.")
    out.append("// Source: NASA NESC F-16 S-119 (DAVE-ML 2.0) model, NASA/TM-2015-218675 check-case package.")
    out.append("//   F16_aero.dml    SHA-256 " + pinned["F16_aero.dml"])
    out.append("//   F16_prop.dml    SHA-256 " + pinned["F16_prop.dml"])
    out.append("//   F16_inertia.dml SHA-256 " + pinned["F16_inertia.dml"])
    out.append("// Lineage: NASA TP-1538 (1979) wind-tunnel data -> Stevens & Lewis F-16 example -> Morelli f16_aero.m")
    out.append("// -> Garza & Morelli NASA/TM-2003-212145 -> Jackson (NASA LaRC) DAVE-ML. NTRS: work of the US")
    out.append("// Government, public use permitted. Numbers are copied, never edited.")
    out.append("// </auto-generated>")
    out.append("namespace MaverickFresh.FlightDynamics.F16Nesc")
    out.append("{")
    out.append("    /// <summary>")
    out.append("    /// Frozen NASA NESC F-16 tables (aerodynamics, thrust, mass) for the NESC-configuration pilot aircraft.")
    out.append("    /// Gridded tables are flattened in DAVE-ML order: the LAST breakpoint listed for a table varies fastest.")
    out.append("    /// Every lookup holds at the table edges (DAVE-ML extrapolate=\"neither\" on every input).")
    out.append("    /// Generated; see the header for the source hashes.")
    out.append("    /// </summary>")
    out.append("    public static class MavF16NescTables")
    out.append("    {")
    out.append('        public const string AeroDmlSha256 = "%s";' % pinned["F16_aero.dml"])
    out.append('        public const string PropDmlSha256 = "%s";' % pinned["F16_prop.dml"])
    out.append('        public const string InertiaDmlSha256 = "%s";' % pinned["F16_inertia.dml"])
    out.append("")
    out.append("        /// <summary>Degrees per radian as the source computes it: 180 / 3.14159265 (a truncated pi, kept exactly).</summary>")
    out.append("        public const double Rtd = 180.0 / 3.14159265;")
    for k, v in consts.items():
        out.append("        public const double %s = %r;" % (k, v))
    out.append("")
    for cs_name, bp in BREAKPOINTS:
        vals = bps[bp]
        out.append("        /// <summary>Breakpoints %s (%d values).</summary>" % (bp, len(vals)))
        out.append("        public static readonly double[] %s =" % cs_name)
        out.append("        {")
        out.append(cs_array(vals))
        out.append("        };")
        out.append("")
    for cs_name, tname, expected in AERO_TABLES:
        data = check_function_order(aero, atables, tname, expected)
        dims = [len(bps[b]) for b in expected]
        n = 1
        for d in dims:
            n *= d
        if len(data) != n:
            sys.exit("%s has %d values, expected %d" % (tname, len(data), n))
        out.append("        /// <summary>%s, breakpoints [%s] (last fastest), %s values.</summary>"
                   % (tname, ", ".join(expected), " x ".join(str(d) for d in dims)))
        out.append("        public static readonly double[] %s =" % cs_name)
        out.append("        {")
        out.append(cs_array(data))
        out.append("        };")
        out.append("")
    for cs_name, tname, expected in THRUST_TABLES:
        data = check_function_order(prop, ptables, tname, expected)
        dims = [len(bps[b]) for b in expected]
        if len(data) != dims[0] * dims[1]:
            sys.exit("%s size mismatch" % tname)
        out.append("        /// <summary>%s, lbf, breakpoints [%s] (last fastest), %s values.</summary>"
                   % (tname, ", ".join(expected), " x ".join(str(d) for d in dims)))
        out.append("        public static readonly double[] %s =" % cs_name)
        out.append("        {")
        out.append(cs_array(data, per_line=6))
        out.append("        };")
        out.append("")
    out.append("    }")
    out.append("}")

    with open(args.out, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(out) + "\n")
    print("wrote " + args.out)


if __name__ == "__main__":
    main()
