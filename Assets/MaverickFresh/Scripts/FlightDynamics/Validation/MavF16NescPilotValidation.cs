#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;
using MaverickFresh.FlightDynamics.F16Nesc;

namespace MaverickFresh.FlightDynamics.Validation
{
    /// <summary>
    /// Edit-mode validation of the NESC-configuration F-16 pilot aircraft (F16_NESC_S119_PILOT_CONTROLLED_V1).
    ///
    /// Every production number is checked against something that is NOT production code: NASA's own
    /// static check-shots, or the independent minimal DAVE-ML interpreter <see cref="MavDaveMlEvaluator"/>
    /// reading NASA's files at run time, or an independent computation written here.
    ///
    /// NASA's files are not committed. They are read from the folder of the path in
    /// MAVERICK_NESC_F16_AERO_DML / -nescF16AeroDml (the R1 convention; F16_prop.dml and F16_inertia.dml
    /// sit next to F16_aero.dml) and must carry the pinned SHA-256 values. Without them the suite reports
    /// NOT RUN as a failure.
    ///
    ///   [N0] identity: the three source hashes equal the generated tables' header
    ///   [N1] every node of the 18 aero and 3 thrust tables equals the evaluator's table function
    ///   [N2] the 16 NASA aero check-shots (production about the MRC) and the evaluator at the same inputs
    ///   [N3] seeded 5 000-point sweep incl. out-of-domain inputs: production == evaluator
    ///   [N4] MRC -> CG transfer against an independent dimensional r x F
    ///   [N5] the Unity component: unit conversions, float path, surface-sign derivatives
    ///   [N6] thrust: NASA check-shots, sweep vs evaluator, PWR mapping, monotonicity, load shape
    ///   [N7] mass and an independently rebuilt inertia tensor (Ixz sign) in Unity axes
    ///   [N8] environment granted / refused
    ///   [N9] trim: production solver vs an independent trim on the evaluator; NASA case 11 reproduced
    ///   [N10] ownership matrix
    ///   [N11] Mach governor properties
    ///   [N12] the pilot law equals MavF16ControlLawV01.Compute below the governor band
    /// </summary>
    public static class MavF16NescPilotValidation
    {
        public const string EnvironmentVariable = "MAVERICK_NESC_F16_AERO_DML";
        public const string CommandLineArgument = "-nescF16AeroDml";

        private const double Ft = 0.3048;
        private const double Lbf = 4.4482216152605;
        private const double Slug = 14.59390294;
        private const double SlugFt2 = 1.3558179483314;

        private static readonly string[] AeroOutputs =
        {
            "aeroBodyForceCoefficient_X", "aeroBodyForceCoefficient_Y", "aeroBodyForceCoefficient_Z",
            "aeroBodyMomentCoefficient_Roll", "aeroBodyMomentCoefficient_Pitch", "aeroBodyMomentCoefficient_Yaw"
        };

        private static int passed, failed;
        private static StringBuilder report;

        public static string RunAll(out int passedCount, out int failedCount)
        {
            passed = failed = 0;
            report = new StringBuilder(32768);
            report.AppendLine("NESC-configuration F-16 pilot aircraft (" + MavF16NescPilotIdentity.ConfigurationId + ") - edit-mode validation");
            try
            {
                string aeroPath = ResolvePath();
                string dir = aeroPath != null ? Path.GetDirectoryName(aeroPath) : null;
                string propPath = dir != null ? Path.Combine(dir, "F16_prop.dml") : null;
                string inertiaPath = dir != null ? Path.Combine(dir, "F16_inertia.dml") : null;

                if (aeroPath == null || !File.Exists(aeroPath) || !File.Exists(propPath) || !File.Exists(inertiaPath))
                {
                    Check(false, "N0", "NOT RUN: NASA F16_aero.dml / F16_prop.dml / F16_inertia.dml not available (set "
                        + EnvironmentVariable + " or " + CommandLineArgument + "); this suite cannot pass without its source data");
                }
                else
                {
                    byte[] aeroBytes = File.ReadAllBytes(aeroPath);
                    byte[] propBytes = File.ReadAllBytes(propPath);
                    byte[] inertiaBytes = File.ReadAllBytes(inertiaPath);
                    bool idOk = Identity(aeroBytes, propBytes, inertiaBytes);
                    if (idOk)
                    {
                        MavDaveMlEvaluator aero = MavDaveMlEvaluator.Load(Encoding.UTF8.GetString(aeroBytes));
                        MavDaveMlEvaluator prop = MavDaveMlEvaluator.Load(Encoding.UTF8.GetString(propBytes));
                        MavDaveMlEvaluator inertia = MavDaveMlEvaluator.Load(Encoding.UTF8.GetString(inertiaBytes));
                        TableNodes(aero, prop);
                        AeroCheckShots(aero);
                        AeroSweep(aero);
                        CgTransfer(aero);
                        ComponentPath(aero);
                        Thrust(prop);
                        MassAndInertia(inertia);
                        EnvironmentGrant();
                        Trim(aero, prop);
                        Ownership();
                        Governor();
                        PilotLawEquivalence();
                    }
                }
            }
            catch (Exception ex)
            {
                Check(false, "EXC", "unexpected exception: " + ex);
            }

            report.AppendLine();
            report.AppendLine("RESULT: " + (failed == 0 ? "PASS" : "FAIL") + " passed=" + passed + " failed=" + failed);
            passedCount = passed;
            failedCount = failed;
            return report.ToString();
        }

        // ------------------------------------------------------------------ [N0]

        private static bool Identity(byte[] aero, byte[] prop, byte[] inertia)
        {
            report.AppendLine();
            report.AppendLine("[N0] Source identity");
            string a = Sha256(aero), p = Sha256(prop), i = Sha256(inertia);
            bool ok = a == MavF16NescTables.AeroDmlSha256 && p == MavF16NescTables.PropDmlSha256 && i == MavF16NescTables.InertiaDmlSha256;
            Check(a == MavF16NescTables.AeroDmlSha256, "N0", "F16_aero.dml SHA-256 " + a + " equals the generated tables' pinned value");
            Check(p == MavF16NescTables.PropDmlSha256, "N0", "F16_prop.dml SHA-256 " + p + " equals the generated tables' pinned value");
            Check(i == MavF16NescTables.InertiaDmlSha256, "N0", "F16_inertia.dml SHA-256 " + i + " equals the generated tables' pinned value");
            Check(MavF16NescTables.AeroDmlSha256 == MavNasaF16StaticAeroValidation.PinnedAeroDmlSha256, "N0",
                "the generated aero pin equals the R1 suite's pin (one dataset, never substituted)");
            return ok;
        }

        // ------------------------------------------------------------------ [N1]

        private struct TableSpec
        {
            public string varId;
            public double[] data;
            public string bp1Var;   // null for 1-D
            public double[] bp1;
            public string bp2Var;
            public double[] bp2;
        }

        private static void TableNodes(MavDaveMlEvaluator aero, MavDaveMlEvaluator prop)
        {
            report.AppendLine();
            report.AppendLine("[N1] Every table node: production lookup == evaluator table function");
            double[] a = MavF16NescTables.Alpha1Deg, b1 = MavF16NescTables.Beta1AbsDeg, b2 = MavF16NescTables.Beta2Deg, de = MavF16NescTables.De1Deg;
            TableSpec[] aeroSpecs =
            {
                T2("cxt", MavF16NescTables.Cx, "el", de, "alpha", a),
                T1("czt", MavF16NescTables.Cz0, "alpha", a),
                T2("cmt", MavF16NescTables.Cm0, "el", de, "alpha", a),
                T2("absCl0", MavF16NescTables.Cl0Abs, "beta", b1, "alpha", a),
                T2("absCn0", MavF16NescTables.Cn0Abs, "beta", b1, "alpha", a),
                T1("cxq", MavF16NescTables.Cxq, "alpha", a), T1("cyr", MavF16NescTables.Cyr, "alpha", a),
                T1("cyp", MavF16NescTables.Cyp, "alpha", a), T1("czq", MavF16NescTables.Czq, "alpha", a),
                T1("clr", MavF16NescTables.Clr, "alpha", a), T1("clp", MavF16NescTables.Clp, "alpha", a),
                T1("cmq", MavF16NescTables.Cmq, "alpha", a), T1("cnr", MavF16NescTables.Cnr, "alpha", a),
                T1("cnp", MavF16NescTables.Cnp, "alpha", a),
                T2("dclda", MavF16NescTables.Dlda, "beta", b2, "alpha", a), T2("dcldr", MavF16NescTables.Dldr, "beta", b2, "alpha", a),
                T2("dcnda", MavF16NescTables.Dnda, "beta", b2, "alpha", a), T2("dcndr", MavF16NescTables.Dndr, "beta", b2, "alpha", a),
            };

            int nodes = 0;
            double worst = 0.0;
            foreach (TableSpec s in aeroSpecs)
            {
                double w = CompareNodes(aero, s, ref nodes, new Dictionary<string, double>
                {
                    { "vt", 500.0 }, { "alpha", 0.0 }, { "beta", 0.0 }, { "p", 0.0 }, { "q", 0.0 }, { "r", 0.0 },
                    { "el", 0.0 }, { "ail", 0.0 }, { "rdr", 0.0 }
                });
                worst = Math.Max(worst, w);
            }
            // Gate basis: at a node the interpolation arithmetic a + 1*(b - a) may differ from b by one ulp
            // (|coefficients| < 4, so <= 1e-15). History: the first run gated this at exactly 0 and failed at
            // 2.8e-17 on the last node; no value changed.
            Check(nodes == 5 * 12 * 2 + 12 + 7 * 12 * 2 + 9 * 12 + 4 * 7 * 12 && worst <= 1e-15, "N1",
                "18 aero tables, " + nodes + " nodes: production == evaluator to rounding (worst |d| " + E(worst) + ", gate 1e-15)");

            int tnodes = 0;
            double tworst = 0.0;
            TableSpec[] thrustSpecs =
            {
                T2("T_IDLE", MavF16NescTables.TIdle, "RMACH", MavF16NescTables.MachPts, "ALT", MavF16NescTables.AltPtsFt),
                T2("T_MIL", MavF16NescTables.TMil, "RMACH", MavF16NescTables.MachPts, "ALT", MavF16NescTables.AltPtsFt),
                T2("T_MAX", MavF16NescTables.TMax, "RMACH", MavF16NescTables.MachPts, "ALT", MavF16NescTables.AltPtsFt),
            };
            foreach (TableSpec s in thrustSpecs)
                tworst = Math.Max(tworst, CompareNodes(prop, s, ref tnodes, new Dictionary<string, double> { { "PWR", 0.0 }, { "RMACH", 0.0 }, { "ALT", 0.0 } }));
            Check(tnodes == 108 && tworst == 0.0, "N1", "3 thrust tables, " + tnodes + " nodes: production == evaluator exactly (worst |d| " + E(tworst) + " lbf)");
        }

        private static TableSpec T1(string varId, double[] data, string v, double[] bp)
        {
            return new TableSpec { varId = varId, data = data, bp2Var = v, bp2 = bp };
        }

        private static TableSpec T2(string varId, double[] data, string v1, double[] bp1, string v2, double[] bp2)
        {
            return new TableSpec { varId = varId, data = data, bp1Var = v1, bp1 = bp1, bp2Var = v2, bp2 = bp2 };
        }

        private static double CompareNodes(MavDaveMlEvaluator e, TableSpec s, ref int nodes, Dictionary<string, double> baseInputs)
        {
            double worst = 0.0;
            int n1 = s.bp1 != null ? s.bp1.Length : 1;
            for (int i = 0; i < n1; i++)
            {
                for (int j = 0; j < s.bp2.Length; j++)
                {
                    Dictionary<string, double> inputs = new Dictionary<string, double>(baseInputs);
                    inputs[s.bp2Var] = s.bp2[j];
                    double prod;
                    if (s.bp1 != null)
                    {
                        inputs[s.bp1Var] = s.bp1[i];
                        prod = MavF16NescAero.Lookup2(s.data, s.bp1, s.bp1[i], s.bp2, s.bp2[j]);
                    }
                    else
                    {
                        prod = MavF16NescAero.Lookup1(s.data, s.bp2, s.bp2[j]);
                    }

                    e.SetInputs(inputs);
                    worst = Math.Max(worst, Math.Abs(e.Get(s.varId) - prod));
                    nodes++;
                }
            }
            return worst;
        }

        // ------------------------------------------------------------------ [N2] / [N3]

        private struct AeroIn
        {
            public double vt, alpha, beta, p, q, r, el, ail, rdr;
        }

        private static double[] Production(AeroIn x, double xcg, bool aboutMrc)
        {
            MavF16NescCoefficients mrc, cg;
            MavF16NescEdgeHolds holds;
            MavF16NescAero.Evaluate(x.vt, x.alpha, x.beta, x.p, x.q, x.r, x.el, x.ail, x.rdr, xcg, out mrc, out cg, out holds);
            MavF16NescCoefficients c = aboutMrc ? mrc : cg;
            return new[] { c.cx, c.cy, c.cz, c.cl, c.cm, c.cn };
        }

        private static double[] Evaluator(MavDaveMlEvaluator e, AeroIn x)
        {
            e.SetInputs(new Dictionary<string, double>
            {
                { "vt", x.vt }, { "alpha", x.alpha }, { "beta", x.beta }, { "p", x.p }, { "q", x.q }, { "r", x.r },
                { "el", x.el }, { "ail", x.ail }, { "rdr", x.rdr }
            });
            double[] o = new double[6];
            for (int i = 0; i < 6; i++) o[i] = e.Get(AeroOutputs[i]);
            return o;
        }

        private static void AeroCheckShots(MavDaveMlEvaluator aero)
        {
            report.AppendLine();
            report.AppendLine("[N2] NASA's 16 aero check-shots: production (about the MRC, as the file reports) and the evaluator");
            Check(aero.StaticShots.Count == 16, "N2", "16 static check-shots present (found " + aero.StaticShots.Count + ")");
            int ok = 0;
            double worst = 0.0, worstVsEval = 0.0;
            foreach (MavDaveMlEvaluator.StaticShot shot in aero.StaticShots)
            {
                Dictionary<string, double> inputs = new Dictionary<string, double>();
                foreach (MavDaveMlEvaluator.CheckSignal s in shot.inputs) inputs[s.name] = s.value;
                aero.SetInputs(inputs);
                AeroIn x = new AeroIn
                {
                    vt = aero.Get("vt"), alpha = aero.Get("alpha"), beta = aero.Get("beta"),
                    p = aero.Get("p"), q = aero.Get("q"), r = aero.Get("r"),
                    el = aero.Get("el"), ail = aero.Get("ail"), rdr = aero.Get("rdr")
                };
                double[] prod = Production(x, 0.35, true);
                double[] eval = Evaluator(aero, x);
                bool shotOk = shot.outputs.Count > 0;
                foreach (MavDaveMlEvaluator.CheckSignal s in shot.outputs)
                {
                    int k = Array.IndexOf(AeroOutputs, s.name);
                    if (k < 0) continue;
                    double err = Math.Abs(prod[k] - s.value);
                    worst = Math.Max(worst, err);
                    shotOk &= err <= s.tol;
                }
                for (int k = 0; k < 6; k++) worstVsEval = Math.Max(worstVsEval, Math.Abs(prod[k] - eval[k]));
                if (shotOk) ok++;
            }
            Check(ok == aero.StaticShots.Count, "N2", "production reproduces " + ok + "/" + aero.StaticShots.Count
                + " NASA check-shots within the file's tolerance (worst |err| " + E(worst) + ")");
            Check(worstVsEval <= 1e-12, "N2", "production == evaluator at the check-shot inputs (worst |d| " + E(worstVsEval) + ")");
        }

        private static void AeroSweep(MavDaveMlEvaluator aero)
        {
            report.AppendLine();
            report.AppendLine("[N3] Seeded sweep, 5 000 points, including inputs outside every table: production == evaluator");
            System.Random rng = new System.Random(16016);
            double worst = 0.0;
            int outside = 0;
            for (int n = 0; n < 5000; n++)
            {
                AeroIn x = new AeroIn
                {
                    vt = 50.0 + 1000.0 * rng.NextDouble(),
                    alpha = -20.0 + 75.0 * rng.NextDouble(),
                    beta = -40.0 + 80.0 * rng.NextDouble(),
                    p = -3.0 + 6.0 * rng.NextDouble(),
                    q = -1.5 + 3.0 * rng.NextDouble(),
                    r = -1.5 + 3.0 * rng.NextDouble(),
                    el = -30.0 + 60.0 * rng.NextDouble(),
                    ail = -21.5 + 43.0 * rng.NextDouble(),
                    rdr = -30.0 + 60.0 * rng.NextDouble()
                };
                if (x.alpha < -10 || x.alpha > 45 || Math.Abs(x.beta) > 30 || Math.Abs(x.el) > 24) outside++;
                double[] prod = Production(x, 0.35, true);
                double[] eval = Evaluator(aero, x);
                for (int k = 0; k < 6; k++)
                {
                    double scale = Math.Max(1.0, Math.Abs(eval[k]));
                    worst = Math.Max(worst, Math.Abs(prod[k] - eval[k]) / scale);
                }
            }
            Check(worst <= 1e-9, "N3", "5 000 points (" + outside + " with an input outside its table, held at the edge): worst relative |d| " + E(worst) + " (gate 1e-9)");
        }

        // ------------------------------------------------------------------ [N4]

        private static void CgTransfer(MavDaveMlEvaluator aero)
        {
            report.AppendLine();
            report.AppendLine("[N4] MRC -> CG transfer against an independent dimensional r x F");
            System.Random rng = new System.Random(4242);
            double worst = 0.0, worstIdentity = 0.0;
            double qbar = 300.0, S = 300.0, b = 30.0, c = 11.32;
            for (int n = 0; n < 500; n++)
            {
                AeroIn x = new AeroIn
                {
                    vt = 300 + 500 * rng.NextDouble(), alpha = -10 + 55 * rng.NextDouble(), beta = -30 + 60 * rng.NextDouble(),
                    p = -1 + 2 * rng.NextDouble(), q = -0.5 + rng.NextDouble(), r = -0.5 + rng.NextDouble(),
                    el = -24 + 48 * rng.NextDouble(), ail = -21.5 + 43 * rng.NextDouble(), rdr = -30 + 60 * rng.NextDouble()
                };
                double xcg = 0.15 + 0.3 * rng.NextDouble();
                double[] mrc = Evaluator(aero, x);
                // Dimensional loads about the MRC (lbf, ft-lbf), body axes x fwd, y right, z down.
                double[] F = { qbar * S * mrc[0], qbar * S * mrc[1], qbar * S * mrc[2] };
                double[] Mm = { qbar * S * b * mrc[3], qbar * S * c * mrc[4], qbar * S * b * mrc[5] };
                // Position of the MRC relative to the CG: the MRC is (0.35 - xcg)*cbar AFT of the CG -> negative x.
                double[] rr = { -(0.35 - xcg) * c, 0.0, 0.0 };
                double[] rxF = { rr[1] * F[2] - rr[2] * F[1], rr[2] * F[0] - rr[0] * F[2], rr[0] * F[1] - rr[1] * F[0] };
                double[] Mcg = { Mm[0] + rxF[0], Mm[1] + rxF[1], Mm[2] + rxF[2] };
                double[] expect = { Mcg[0] / (qbar * S * b), Mcg[1] / (qbar * S * c), Mcg[2] / (qbar * S * b) };
                double[] prod = Production(x, xcg, false);
                for (int k = 0; k < 3; k++) worst = Math.Max(worst, Math.Abs(prod[3 + k] - expect[k]));
                double[] prod35 = Production(x, 0.35, false);
                for (int k = 0; k < 6; k++) worstIdentity = Math.Max(worstIdentity, Math.Abs(prod35[k] - mrc[k]));
            }
            Check(worst <= 1e-12, "N4", "500 points, CG 0.15..0.45 MAC: production CG moments == evaluator MRC moments + r x F (worst |d| " + E(worst) + ")");
            Check(worstIdentity <= 1e-12, "N4", "at xcg = 0.35 the CG coefficients equal the MRC coefficients (worst |d| " + E(worstIdentity) + ")");
        }

        // ------------------------------------------------------------------ [N5]

        private static void ComponentPath(MavDaveMlEvaluator aero)
        {
            report.AppendLine();
            report.AppendLine("[N5] Unity component path (SI state -> ft, deg; float output) and surface-sign derivatives");
            GameObject go = new GameObject("nesc-aero-component-probe");
            go.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                MavF16NescAeroModel model = go.AddComponent<MavF16NescAeroModel>();
                MavAeroReferenceGeometry g = model.referenceGeometry;
                Check(Math.Abs(g.wingAreaM2 - 300 * Ft * Ft) < 1e-4 && Math.Abs(g.wingSpanM - 30 * Ft) < 1e-5 && Math.Abs(g.meanAerodynamicChordM - 11.32 * Ft) < 1e-5,
                    "N5", "reference geometry 300 ft^2 / 30 ft / 11.32 ft in SI (" + g.wingAreaM2 + " m^2, " + g.wingSpanM + " m, " + g.meanAerodynamicChordM + " m)");

                System.Random rng = new System.Random(5555);
                double worst = 0.0;
                for (int n = 0; n < 300; n++)
                {
                    float vMps = (float)(60 + 200 * rng.NextDouble());
                    float alphaRad = (float)((-10 + 55 * rng.NextDouble()) * Math.PI / 180.0);
                    float betaRad = (float)((-30 + 60 * rng.NextDouble()) * Math.PI / 180.0);
                    Vector3 rates = new Vector3((float)(-1 + 2 * rng.NextDouble()), (float)(-0.5 + rng.NextDouble()), (float)(-0.5 + rng.NextDouble()));
                    MavControlInput u = new MavControlInput
                    {
                        elevatorDeg = (float)(-24 + 48 * rng.NextDouble()),
                        aileronDeg = (float)(-21.5 + 43 * rng.NextDouble()),
                        rudderDeg = (float)(-30 + 60 * rng.NextDouble())
                    };
                    MavFlightState s = new MavFlightState { trueAirspeedMps = vMps, alphaRad = alphaRad, betaRad = betaRad, aeroBodyRatesRadSec = rates };
                    MavAeroCoefficients got = model.Evaluate(s, u, new MavAtmosphereSample());

                    AeroIn x = new AeroIn
                    {
                        vt = vMps / Ft, alpha = alphaRad * 180.0 / Math.PI, beta = betaRad * 180.0 / Math.PI,
                        p = rates.x, q = rates.y, r = rates.z, el = u.elevatorDeg, ail = u.aileronDeg, rdr = u.rudderDeg
                    };
                    double[] mrc = Evaluator(aero, x);
                    // Independent transfer to 0.25 MAC (same r x F as [N4], written out).
                    double dcm = 0.10 * mrc[2];
                    double dcn = -0.10 * (11.32 / 30.0) * mrc[1];
                    double[] expect = { mrc[0], mrc[1], mrc[2], mrc[3], mrc[4] + dcm, mrc[5] + dcn };
                    float[] gotA = { got.cx, got.cy, got.cz, got.cl, got.cm, got.cn };
                    for (int k = 0; k < 6; k++)
                        worst = Math.Max(worst, Math.Abs(gotA[k] - expect[k]) / Math.Max(1.0, Math.Abs(expect[k])));
                }
                Check(worst <= 2e-6, "N5", "300 SI states through the component == evaluator + transfer to 0.25 MAC (worst relative |d| " + E(worst) + ", float output)");

                // Signs the Maverick control law relies on (MavF16ControlLawV01: surfaceSign* = -1).
                MavFlightState trimLike = new MavFlightState { trueAirspeedMps = 170f, alphaRad = 3f * Mathf.Deg2Rad };
                MavAeroCoefficients c0 = model.Evaluate(trimLike, new MavControlInput(), new MavAtmosphereSample());
                MavAeroCoefficients ce = model.Evaluate(trimLike, new MavControlInput { elevatorDeg = 2f }, new MavAtmosphereSample());
                MavAeroCoefficients ca = model.Evaluate(trimLike, new MavControlInput { aileronDeg = 2f }, new MavAtmosphereSample());
                MavAeroCoefficients cr = model.Evaluate(trimLike, new MavControlInput { rudderDeg = 2f }, new MavAtmosphereSample());
                Check(ce.cm < c0.cm, "N5", "positive elevator gives a nose-DOWN pitching moment (dCm " + E(ce.cm - c0.cm) + "), as V01's surfaceSignElevator = -1 assumes");
                Check(ca.cl < c0.cl, "N5", "positive aileron gives a LEFT rolling moment (dCl " + E(ca.cl - c0.cl) + "), as V01's surfaceSignAileron = -1 assumes");
                Check(cr.cn < c0.cn, "N5", "positive rudder gives a nose-LEFT yawing moment (dCn " + E(cr.cn - c0.cn) + "), as V01's surfaceSignRudder = -1 assumes");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ------------------------------------------------------------------ [N6]

        private static void Thrust(MavDaveMlEvaluator prop)
        {
            report.AppendLine();
            report.AppendLine("[N6] Thrust (F16_prop.dml)");
            int ok = 0;
            double worst = 0.0;
            foreach (MavDaveMlEvaluator.StaticShot shot in prop.StaticShots)
            {
                Dictionary<string, double> inputs = new Dictionary<string, double>();
                foreach (MavDaveMlEvaluator.CheckSignal s in shot.inputs) inputs[s.name] = s.value;
                prop.SetInputs(inputs);
                double got = MavF16NescThrust.SteadyThrustLbf(prop.Get("PWR"), prop.Get("ALT"), prop.Get("RMACH"));
                bool shotOk = false;
                foreach (MavDaveMlEvaluator.CheckSignal s in shot.outputs)
                {
                    if (s.name != "FEX" && prop.IdForName(s.name) != "FEX") continue;
                    double err = Math.Abs(got - s.value);
                    worst = Math.Max(worst, err);
                    shotOk = err <= Math.Max(s.tol, 1e-9);
                }
                if (shotOk) ok++;
            }
            Check(prop.StaticShots.Count > 0 && ok == prop.StaticShots.Count, "N6", "production reproduces " + ok + "/" + prop.StaticShots.Count
                + " NASA propulsion check-shots (worst |err| " + E(worst) + " lbf)");

            System.Random rng = new System.Random(6006);
            double sweepWorst = 0.0;
            for (int n = 0; n < 2000; n++)
            {
                double pwr = 100 * rng.NextDouble(), alt = -5000 + 60000 * rng.NextDouble(), mach = -0.1 + 1.3 * rng.NextDouble();
                prop.SetInputs(new Dictionary<string, double> { { "PWR", pwr }, { "ALT", alt }, { "RMACH", mach } });
                double e = prop.Get("FEX");
                sweepWorst = Math.Max(sweepWorst, Math.Abs(MavF16NescThrust.SteadyThrustLbf(pwr, alt, mach) - e) / Math.Max(1.0, Math.Abs(e)));
            }
            Check(sweepWorst <= 1e-12, "N6", "2 000-point sweep incl. altitude/Mach outside the tables: production == evaluator (worst relative |d| " + E(sweepWorst) + ")");

            Check(MavF16NescThrust.ThrottleToPwr(0.5) == 50.0 && MavF16NescThrust.ThrottleToPwr(1.0) == 100.0 && MavF16NescThrust.ThrottleToPwr(-1.0) == 0.0 && MavF16NescThrust.ThrottleToPwr(2.0) == 100.0,
                "N6", "PWR = 100*throttle, clamped (0.5 -> MIL 50, 1 -> MAX 100)");

            bool monotone = true;
            double[] alts = { 0, 10013, 30000 };
            double[] machs = { 0.0, 0.3, 0.52, 0.6 };
            foreach (double h in alts)
                foreach (double m in machs)
                {
                    double prev = double.NegativeInfinity;
                    for (int k = 0; k <= 100; k++)
                    {
                        double t = MavF16NescThrust.SteadyThrustLbf(k, h, m);
                        if (t < prev - 1e-9) monotone = false;
                        prev = t;
                    }
                }
            Check(monotone, "N6", "thrust is non-decreasing in PWR 0..100 at 12 altitude/Mach points (sea level..30 000 ft, Mach 0..0.6)");

            MavPropulsiveLoads loads = MavF16NescThrustModel.ComputeLoads((float)(10013 * Ft), 0.52f, 0.5f, null);
            double expectN = MavF16NescThrust.SteadyThrustLbf(50, 10013 * Ft / Ft, 0.52) * Lbf;
            Check(Math.Abs(loads.forceAeroBodyN.x - expectN) <= 1e-3 * Math.Max(1.0, expectN) && loads.forceAeroBodyN.y == 0f && loads.forceAeroBodyN.z == 0f
                && loads.momentAeroBodyNm == Vector3.zero && loads.hasAuthoritativeData && loads.contributingEngineCount == 1,
                "N6", "component loads: force along +X only (" + loads.forceAeroBodyN.x.ToString("F1", CultureInfo.InvariantCulture) + " N at MIL, 10 013 ft, M0.52), zero moment, one engine, authoritative");
        }

        // ------------------------------------------------------------------ [N7]

        private static void MassAndInertia(MavDaveMlEvaluator inertia)
        {
            report.AppendLine();
            report.AppendLine("[N7] Mass and inertia (F16_inertia.dml), Unity axes");
            inertia.SetInputs(new Dictionary<string, double> { { "CG_PCT_MAC", 25.0 } });
            double m = inertia.Get("XMASS"), ixx = inertia.Get("XIXX"), iyy = inertia.Get("XIYY"), izz = inertia.Get("XIZZ"), izx = inertia.Get("XIZX");
            Check(m == MavF16NescTables.MassSlug && ixx == MavF16NescTables.IxxSlugFt2 && iyy == MavF16NescTables.IyySlugFt2
                && izz == MavF16NescTables.IzzSlugFt2 && izx == MavF16NescTables.IzxSlugFt2,
                "N7", "generated mass/inertia equal the file (" + m + " slug; " + ixx + ", " + iyy + ", " + izz + ", Izx " + izx + " slug-ft^2)");
            Check(Math.Abs(inertia.Get("DXCG") - 0.01 * 11.32 * 10.0) < 1e-12, "N7",
                "the file's DXCG at CG 25 % MAC is +1.132 ft (CG forward of the 35 % MRC), the arm used in the transfer");

            MavMassProperties mp = MavF16NescMassReference.CreateUnityMassProperties(Vector3.zero);
            Check(Math.Abs(mp.massKg - m * Slug) <= 1e-3, "N7", "Unity mass " + mp.massKg + " kg == 637.1595 slug converted");
            report.AppendLine("  REPORT [N7] configuration kept distinct: NESC DML 637.1595 slug (used); frozen Maverick F-16 637.16 slug (TP-1538, untouched); NASA Vol II Table 7 prints 637.26 slug");

            // Independent Unity-local tensor: R * I_body * R^T with Unity x = body y, Unity y = -body z, Unity z = body x.
            double[,] ib = { { ixx, 0, -izx }, { 0, iyy, 0 }, { -izx, 0, izz } };
            double[,] R = { { 0, 1, 0 }, { 0, 0, -1 }, { 1, 0, 0 } };
            double[,] iu = Mul(Mul(R, ib), T(R));
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) iu[i, j] *= SlugFt2;
            Check(iu[1, 2] > 0 && Math.Abs(iu[1, 2] - izx * SlugFt2) < 1e-6, "N7", "Unity-local Y/Z product of inertia is +Ixz (" + iu[1, 2].ToString("F3", CultureInfo.InvariantCulture) + " kg m^2)");

            // Rebuild from the Rigidbody representation: Q diag(principal) Q^T, Q = rotation about Unity X.
            double th = mp.inertiaTensorRotationEulerDeg.x * Math.PI / 180.0;
            double[,] Q = { { 1, 0, 0 }, { 0, Math.Cos(th), -Math.Sin(th) }, { 0, Math.Sin(th), Math.Cos(th) } };
            double[,] D = { { mp.inertiaTensorKgM2.x, 0, 0 }, { 0, mp.inertiaTensorKgM2.y, 0 }, { 0, 0, mp.inertiaTensorKgM2.z } };
            double[,] rebuilt = Mul(Mul(Q, D), T(Q));
            double worst = 0.0;
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) worst = Math.Max(worst, Math.Abs(rebuilt[i, j] - iu[i, j]) / iu[0, 0]);
            Check(worst <= 1e-6, "N7", "principal moments + rotation rebuild the independent Unity-local tensor (worst relative |d| " + E(worst) + ")");
        }

        private static double[,] Mul(double[,] a, double[,] b)
        {
            double[,] r = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) for (int k = 0; k < 3; k++) r[i, j] += a[i, k] * b[k, j];
            return r;
        }

        private static double[,] T(double[,] a)
        {
            double[,] r = new double[3, 3];
            for (int i = 0; i < 3; i++) for (int j = 0; j < 3; j++) r[i, j] = a[j, i];
            return r;
        }

        // ------------------------------------------------------------------ [N9]

        /// <summary>Independent ISA troposphere (double), geometric altitude, R 287.05287, as the shared model's convention.</summary>
        private static void IsaGeometric(double hM, out double rho, out double a)
        {
            double t = 288.15 - 0.0065 * hM;
            double p = 101325.0 * Math.Pow(t / 288.15, 9.80665 / (0.0065 * 287.05287));
            rho = p / (287.05287 * t);
            a = Math.Sqrt(1.4 * 287.05287 * t);
        }

        /// <summary>Independent US 1976 troposphere at GEOPOTENTIAL altitude (NASA's convention).</summary>
        private static void Us76Geopotential(double hGeometricM, out double rho, out double a)
        {
            const double r0 = 6356766.0;
            double hp = r0 * hGeometricM / (r0 + hGeometricM);
            double t = 288.15 - 0.0065 * hp;
            double p = 101325.0 * Math.Pow(t / 288.15, 9.80665 * 0.0289644 / (8.31432 * 0.0065));
            rho = p * 0.0289644 / (8.31432 * t);
            a = Math.Sqrt(1.4 * 8.31432 / 0.0289644 * t);
        }

        private struct IndependentTrim
        {
            public double alphaDeg, elevatorDeg, thrustLbf, throttle;
            public bool converged;
        }

        /// <summary>
        /// Level-flight trim (gamma = 0, beta = 0, zero rates) on the EVALUATOR's coefficients, with its own
        /// Newton iteration in double precision: X, Z force balance and zero CG pitching moment for
        /// (alpha, elevator, thrust); throttle then from the evaluator's thrust function by bisection.
        /// </summary>
        private static IndependentTrim SolveIndependentTrim(MavDaveMlEvaluator aero, MavDaveMlEvaluator prop,
            double hGeometricM, double vtMps, double gMps2, bool us76Geopotential)
        {
            double rho, a;
            if (us76Geopotential) Us76Geopotential(hGeometricM, out rho, out a); else IsaGeometric(hGeometricM, out rho, out a);
            double qS = 0.5 * rho * vtMps * vtMps * (300 * Ft * Ft);
            double W = MavF16NescTables.MassSlug * Slug * gMps2;

            double[] x = { 3.0, -3.0, 10000.0 };   // alpha deg, elevator deg, thrust N
            IndependentTrim result = new IndependentTrim();
            for (int it = 0; it < 50; it++)
            {
                double[] f = Residual(aero, x, qS, W);
                if (Math.Abs(f[0]) / W < 1e-12 && Math.Abs(f[1]) / W < 1e-12 && Math.Abs(f[2]) < 1e-12) { result.converged = true; break; }
                double[,] J = new double[3, 3];
                double[] hstep = { 1e-6, 1e-6, 1e-3 };
                for (int k = 0; k < 3; k++)
                {
                    double[] xp = (double[])x.Clone(); xp[k] += hstep[k];
                    double[] xm = (double[])x.Clone(); xm[k] -= hstep[k];
                    double[] fp = Residual(aero, xp, qS, W), fm = Residual(aero, xm, qS, W);
                    for (int i = 0; i < 3; i++) J[i, k] = (fp[i] - fm[i]) / (2 * hstep[k]);
                }
                double[] dx = Solve3(J, f);
                for (int k = 0; k < 3; k++) x[k] -= dx[k];
            }
            result.alphaDeg = x[0];
            result.elevatorDeg = x[1];
            result.thrustLbf = x[2] / Lbf;

            double mach = vtMps / a, hFt = hGeometricM / Ft;
            double lo = 0.0, hi = 100.0;
            for (int k = 0; k < 80; k++)
            {
                double mid = 0.5 * (lo + hi);
                prop.SetInputs(new Dictionary<string, double> { { "PWR", mid }, { "ALT", hFt }, { "RMACH", mach } });
                if (prop.Get("FEX") < result.thrustLbf) lo = mid; else hi = mid;
            }
            result.throttle = 0.5 * (lo + hi) / 100.0;
            return result;
        }

        private static double[] Residual(MavDaveMlEvaluator aero, double[] x, double qS, double W)
        {
            double[] c = Evaluator(aero, new AeroIn { vt = 500, alpha = x[0], beta = 0, el = x[1] });
            double cmCg = c[4] + 0.10 * c[2];
            double theta = x[0] * Math.PI / 180.0;   // level flight: theta = alpha
            double fx = qS * c[0] + x[2] - W * Math.Sin(theta);
            double fz = qS * c[2] + W * Math.Cos(theta);
            return new[] { fx, fz, cmCg };
        }

        private static double[] Solve3(double[,] A, double[] b)
        {
            double[,] m = (double[,])A.Clone();
            double[] v = (double[])b.Clone();
            for (int c = 0; c < 3; c++)
            {
                int p = c;
                for (int r = c + 1; r < 3; r++) if (Math.Abs(m[r, c]) > Math.Abs(m[p, c])) p = r;
                for (int k = 0; k < 3; k++) { double t = m[c, k]; m[c, k] = m[p, k]; m[p, k] = t; }
                { double t = v[c]; v[c] = v[p]; v[p] = t; }
                for (int r = c + 1; r < 3; r++)
                {
                    double f = m[r, c] / m[c, c];
                    for (int k = c; k < 3; k++) m[r, k] -= f * m[c, k];
                    v[r] -= f * v[c];
                }
            }
            double[] x = new double[3];
            for (int r = 2; r >= 0; r--)
            {
                double s = v[r];
                for (int k = r + 1; k < 3; k++) s -= m[r, k] * x[k];
                x[r] = s / m[r, r];
            }
            return x;
        }

        // NESC SIM 04 trimmed state at t = 0 (as R1): alpha = theta 2.63872639635 deg; thrust 2 364.65 lbf from m*g*sin(theta) - Fx.
        private const double NescCase11AlphaDeg = 2.63872639635;
        private const double NescCase11ThrustLbf = 2364.65;
        private const double NescCase11Throttle = 0.1390191130965607;
        private const double FlatEquivalentGravityFtS2 = 32.0531;   // R2: reproduces SIM 5's vertical trim on a flat world

        private static void Trim(MavDaveMlEvaluator aero, MavDaveMlEvaluator prop)
        {
            report.AppendLine();
            report.AppendLine("[N9] Trim: production solver vs an independent trim on the evaluator; NASA case 11");
            MavTrimResult spawn = MavF16NescTrimReference.SolveSpawnTrim();
            string usable;
            bool ok = MavF16NescTrimReference.IsUsableForSpawn(spawn, out usable);
            Check(ok, "N9", "production spawn trim at the case-11 condition (" + MavF16NescTrimReference.Case11AltitudeM.ToString("F2", CultureInfo.InvariantCulture)
                + " m, " + MavF16NescTrimReference.Case11TrueAirspeedMps.ToString("F3", CultureInfo.InvariantCulture) + " m/s) is usable: " + usable
                + " | alpha " + F(spawn.alphaDeg) + " deg, elevator " + F(spawn.elevatorDeg) + " deg, throttle " + F(spawn.throttle01) + ", thrust " + F(spawn.requiredThrustN / Lbf) + " lbf");

            IndependentTrim same = SolveIndependentTrim(aero, prop, MavF16NescTrimReference.Case11AltitudeM, MavF16NescTrimReference.Case11TrueAirspeedMps, 9.80665, false);
            Check(same.converged, "N9", "independent trim (evaluator, ISA at geometric altitude, g0 9.80665) converged");
            Check(Math.Abs(spawn.alphaDeg - same.alphaDeg) <= 1e-3 && Math.Abs(spawn.elevatorDeg - same.elevatorDeg) <= 1e-3,
                "N9", "production == independent: alpha " + F(spawn.alphaDeg) + " vs " + F(same.alphaDeg) + ", elevator " + F(spawn.elevatorDeg) + " vs " + F(same.elevatorDeg) + " deg (gate 1e-3 deg)");
            Check(Math.Abs(spawn.throttle01 - same.throttle) <= 1e-3, "N9", "throttle " + F(spawn.throttle01) + " vs " + F(same.throttle) + " (gate 1e-3)");

            IndependentTrim nasa = SolveIndependentTrim(aero, prop, 10013 * Ft, MavF16NescTrimReference.Case11TrueAirspeedMps, FlatEquivalentGravityFtS2 * Ft, true);
            Check(nasa.converged && Math.Abs(nasa.alphaDeg - NescCase11AlphaDeg) <= 0.01, "N9",
                "independent trim with NASA's conventions (US 1976 at geopotential altitude, flat-equivalent g 32.0531 ft/s^2) reproduces SIM 04: alpha "
                + F(nasa.alphaDeg) + " vs " + F(NescCase11AlphaDeg) + " deg (gate 0.01)");
            Check(Math.Abs(nasa.thrustLbf - NescCase11ThrustLbf) / NescCase11ThrustLbf <= 0.01, "N9",
                "thrust " + F(nasa.thrustLbf) + " vs " + F(NescCase11ThrustLbf) + " lbf (gate 1 %), throttle " + F(nasa.throttle) + " vs " + F(NescCase11Throttle));
            report.AppendLine("  REPORT [N9] production (Maverick conventions) minus NASA case 11: alpha " + F(spawn.alphaDeg - NescCase11AlphaDeg)
                + " deg, throttle " + F(spawn.throttle01 - NescCase11Throttle) + " - from g 9.80665 vs 9.76979 m/s^2 and geometric vs geopotential density; not a model difference");
        }

        // ------------------------------------------------------------------ rigs for [N8] / [N10]

        private static MavF16NescPilotRig EditRig(string name, List<GameObject> created)
        {
            return EditRig(name, created, true);
        }

        /// <summary>
        /// <paramref name="hidden"/> false for rigs the ownership authority must be able to FIND: hidden
        /// (HideAndDontSave) objects are not returned by FindObjectsByType, so an armed hidden body would not
        /// block entry. History: the first run used hidden rigs in [N10] and the "another body armed" check failed.
        /// </summary>
        private static MavF16NescPilotRig EditRig(string name, List<GameObject> created, bool hidden)
        {
            MavF16NescPilotRig rig = MavF16NescPilotRig.Create(name, MavF16NescCommandSourceKind.Scripted, false);
            if (hidden)
                rig.gameObject.hideFlags = HideFlags.HideAndDontSave;
            created.Add(rig.gameObject);
            // Edit mode runs no Awake: build and wire the stack explicitly (idempotent).
            rig.EnsureStack();
            return rig;
        }

        private static void DestroyAll(List<GameObject> created)
        {
            for (int i = created.Count - 1; i >= 0; i--)
                if (created[i] != null)
                    UnityEngine.Object.DestroyImmediate(created[i]);
            created.Clear();
        }

        // ------------------------------------------------------------------ [N8]

        private static void EnvironmentGrant()
        {
            report.AppendLine();
            report.AppendLine("[N8] Identity, profile and environment (granted / refused)");
            List<GameObject> created = new List<GameObject>();
            try
            {
                Check(MavF16NescPilotIdentity.ConfigurationId == MavFlightPhysicsOwnership.F16NescPilotControlledConfigurationId
                      && MavF16NescPilotIdentity.ConfigurationId == "F16_NESC_S119_PILOT_CONTROLLED_V1",
                    "N8", "configuration id " + MavF16NescPilotIdentity.ConfigurationId + " is the Core owner's constant");

                MavF16NescPilotRig rig = EditRig("n8-rig", created);
                MavSixDoFBody body = rig.body;
                Check(body.debugProfileValid && body.activeProfile != null && body.activeProfile.profileId == MavF16NescPilotIdentity.ConfigurationId
                      && Math.Abs(body.activeProfile.massProperties.massKg - MavF16NescTables.MassSlug * Slug) < 1e-2
                      && body.activeProfile.envelope.maxMach == 0.6f,
                    "N8", "the rig's built profile is valid, carries the id, the NESC mass and the Mach 0.6 envelope");

                MavFlightEnvironment env = body.ResolveEnvironment(MavF16NescTrimReference.Case11AltitudeM);
                MavAtmosphereSample isa = MavAtmosphereModel.Sample(MavF16NescTrimReference.Case11AltitudeM);
                Check(env.valid && env.densitySource == MavDensitySource.StandardAtmosphere && env.OwnsGravityThroughLoadSet
                      && env.loadSetGravityMps2 == 9.80665f && env.configurationId == MavF16NescPilotIdentity.ConfigurationId
                      && env.atmosphere.densityKgM3 == isa.densityKgM3,
                    "N8", "granted: standard-atmosphere density (" + env.atmosphere.densityKgM3.ToString("F5", CultureInfo.InvariantCulture)
                    + " kg/m^3 at the spawn altitude, bit-identical to the shared model) and g0 9.80665 through the load set");

                string r1, r2, r3, r4;
                bool refusesOthers = !MavF16NescPilotAuthority.TryGrant((string)null, out r1)
                    && !MavF16NescPilotAuthority.TryGrant(MavFlightPhysicsOwnership.F15PilotControlledConfigurationId, out r2)
                    && !MavF16NescPilotAuthority.TryGrant(MavF16NescPilotIdentity.ConfigurationId + " ", out r3)
                    && !MavF16NescPilotAuthority.TryGrant(MavF16NescPilotIdentity.ConfigurationId.ToLowerInvariant(), out r4);
                Check(refusesOthers, "N8", "the authority refuses null, the F-15 pilot id, a trailing-space and a lower-case near match");

                GameObject stranger = new GameObject("n8-stranger");
                stranger.hideFlags = HideFlags.HideAndDontSave;
                created.Add(stranger);
                MavF16NescPilotFlightDynamicsProfile foreign = stranger.AddComponent<MavF16NescPilotFlightDynamicsProfile>();
                MavFlightEnvironment refused = MavF16NescPilotFlightDynamicsProfile.Resolve(foreign, body, isa, MavF16NescTrimReference.Case11AltitudeM);
                Check(!refused.valid, "N8", "refused when the requesting profile is not the body's provider (" + refused.status + ")");
            }
            finally
            {
                DestroyAll(created);
            }
        }

        // ------------------------------------------------------------------ [N10]

        private static void Ownership()
        {
            report.AppendLine();
            report.AppendLine("[N10] Ownership matrix (edit mode; the per-step fault is also flown in Play Mode)");
            List<GameObject> created = new List<GameObject>();
            try
            {
                MavF16NescPilotRig rig = EditRig("n10-rig", created, false);
                MavSixDoFBody body = rig.body;
                string reason;
                bool injected = body.TryApplyInitialKinematicState(new Vector3(0f, 3000f, 0f), Quaternion.identity, new Vector3(0f, 0f, 170f), Vector3.zero, out reason);
                MavFlightPhysicsOwnership gate = rig.gameObject.AddComponent<MavFlightPhysicsOwnership>();
                body.physicsOwnership = gate;
                gate.AttachGovernedBody(body);
                body.NotifyOwnershipChanged();
                Check(injected && gate.owner == MavFlightPhysicsOwner.Legacy && !gate.allowF16NescPilotControlledOwnership && !body.ArmedForLiveFlight,
                    "N10", "default: a new authority is Legacy with the NESC safety hold ON; the body is unarmed");

                string e1, e2, e3;
                bool hold = !gate.TryEnterF16NescPilotControlledOwnership(body, MavF16NescPilotOwnershipGrant.Instance, out e1);
                gate.allowF16NescPilotControlledOwnership = true;
                bool nullGrant = !gate.TryEnterF16NescPilotControlledOwnership(body, null, out e2);
                bool wrongGrant = !gate.TryEnterF16NescPilotControlledOwnership(body, new ForeignGrant(MavFlightPhysicsOwnership.F15PilotControlledConfigurationId), out e3);
                Check(hold && nullGrant && wrongGrant && gate.owner == MavFlightPhysicsOwner.Legacy && !body.ArmedForLiveFlight,
                    "N10", "refused with the hold on, with no grant and with a grant for another id; nothing changed");

                // Another armed body blocks entry.
                MavF16NescPilotRig other = EditRig("n10-other", created, false);
                other.body.ArmedForLiveFlight = true;
                string e4;
                bool blocked = !gate.TryEnterF16NescPilotControlledOwnership(body, MavF16NescPilotOwnershipGrant.Instance, out e4);
                other.body.ArmedForLiveFlight = false;
                Check(blocked && !body.ArmedForLiveFlight, "N10", "refused while another six-DoF body is armed");

                // A frozen Morelli model on the aircraft blocks the grant.
                F16.MavF16AeroModel morelli = rig.gameObject.AddComponent<F16.MavF16AeroModel>();
                string e5;
                bool mixed = !gate.TryEnterF16NescPilotControlledOwnership(body, MavF16NescPilotOwnershipGrant.Instance, out e5);
                UnityEngine.Object.DestroyImmediate(morelli);
                Check(mixed, "N10", "refused with the frozen Morelli model also on the aircraft (" + Short(e5) + ")");

                string e6;
                bool entered = gate.TryEnterF16NescPilotControlledOwnership(body, MavF16NescPilotOwnershipGrant.Instance, out e6);
                gate.EnforceGravityOwnership();
                // The effective-gravity VALUE comes from the body's per-step environment, which no edit-mode step fills;
                // it is gated in Play Mode ([M] in the flight test). History: the first run asserted it here and failed.
                Check(entered && gate.owner == MavFlightPhysicsOwner.F16NescPilotControlled && body.ArmedForLiveFlight
                      && !gate.LegacyPhysicsAllowed && gate.ReplacementPhysicsAllowed
                      && gate.debugGravityProvider == MavGravityProvider.ReplacementLoadSet && !rig.body3d.useGravity,
                    "N10", "granted: owner " + gate.owner + ", armed " + body.ArmedForLiveFlight + ", legacy allowed " + gate.LegacyPhysicsAllowed
                    + ", gravity provider " + gate.debugGravityProvider + ", Rigidbody.useGravity " + rig.body3d.useGravity
                    + (entered ? "" : " | " + e6));

                string e7, e8, e9, e10;
                bool again = !gate.TryEnterF16NescPilotControlledOwnership(body, MavF16NescPilotOwnershipGrant.Instance, out e7);
                gate.allowF15PilotControlledOwnership = true;
                bool f15 = !gate.TryEnterF15PilotControlledOwnership(body, new ForeignGrant(MavFlightPhysicsOwnership.F15PilotControlledConfigurationId), out e8);
                gate.allowReplacementActivation = true;
                bool repl = !gate.TryActivateReplacement(new MavReplacementReadiness(), out e9);
                bool shadow = !gate.TryEnterShadow(out e10);
                Check(again && f15 && repl && shadow && gate.owner == MavFlightPhysicsOwner.F16NescPilotControlled,
                    "N10", "while it owns: re-entry, the F-15 pilot owner, F16Replacement and shadow are all refused");
                bool initRefused = !body.TryApplyInitialKinematicState(Vector3.zero, Quaternion.identity, Vector3.zero, Vector3.zero, out reason);
                Check(initRefused, "N10", "the initial-state writer is refused once armed (" + Short(reason) + ")");

                // Per-step re-verification: tamper, then run the authority's own per-step check.
                rig.law.enabled = false;
                System.Reflection.MethodInfo verify = typeof(MavFlightPhysicsOwnership).GetMethod("VerifyResearchOwnership",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                verify.Invoke(gate, null);
                Check(gate.owner == MavFlightPhysicsOwner.Fault && !body.ArmedForLiveFlight && gate.LegacyPhysicsAllowed,
                    "N10", "a disabled pilot law found by the per-step check drops ownership to Fault and disarms the body ("
                    + Short(gate.debugF16NescPilotOwnershipStatus) + ")");

                bool rules = !MavFlightPhysicsOwnership.ViolatesExclusiveOwnership(MavFlightPhysicsOwner.F16NescPilotControlled)
                    && MavFlightPhysicsOwnership.HasExactlyOneGravitySource(MavFlightPhysicsOwner.F16NescPilotControlled)
                    && MavFlightPhysicsOwnership.ResolveGravityProvider(MavFlightPhysicsOwner.F16Replacement) == MavGravityProvider.UnityRigidbody
                    && MavFlightPhysicsOwnership.ResolveGravityProvider(MavFlightPhysicsOwner.F15PilotControlledResearch) == MavGravityProvider.ReplacementLoadSet
                    && MavFlightPhysicsOwnership.IsLegacyPhysicsAllowed(MavFlightPhysicsOwner.Legacy)
                    && !MavFlightPhysicsOwnership.IsReplacementPhysicsAllowed(MavFlightPhysicsOwner.Shadow);
                bool every = true;
                foreach (MavFlightPhysicsOwner m in (MavFlightPhysicsOwner[])Enum.GetValues(typeof(MavFlightPhysicsOwner)))
                    every &= !MavFlightPhysicsOwnership.ViolatesExclusiveOwnership(m) && MavFlightPhysicsOwnership.HasExactlyOneGravitySource(m);
                Check(rules && every, "N10", "the new owner is exclusive with one gravity source; F16Replacement keeps Unity gravity; every mode is exclusive");
            }
            finally
            {
                DestroyAll(created);
            }
        }

        private sealed class ForeignGrant : IMavResearchOwnershipGrant
        {
            private readonly string id;
            public ForeignGrant(string id) { this.id = id; }
            public string ResearchConfigurationId { get { return id; } }
            public bool TryGrantResearchOwnership(MavSixDoFBody body, out string reason) { reason = "foreign"; return true; }
        }

        // ------------------------------------------------------------------ [N11]

        private static void Governor()
        {
            report.AppendLine();
            report.AppendLine("[N11] Mach governor (MAVERICK_TUNED_NON_AUTHORITATIVE) properties");
            MavF16NescMachGovernorSettings s = MavF16NescMachGovernorSettings.V1();
            MavF16NescMachGovernorDebug d;
            MavPilotCommand full = new MavPilotCommand { pitch = -0.4f, roll = 0.3f, yaw = -0.2f, throttle01 = 1f };

            MavPilotCommand below = MavF16NescMachGovernor.Apply(full, 0.5f, s, out d);
            Check(below.pitch == full.pitch && below.roll == full.roll && below.yaw == full.yaw && below.throttle01 == full.throttle01 && !d.throttleLimited && !d.pitchRaised,
                "N11", "below Mach 0.55 the command passes through unchanged");
            MavPilotCommand mid = MavF16NescMachGovernor.Apply(full, 0.575f, s, out d);
            Check(Math.Abs(mid.throttle01 - 0.5f) < 1e-5 && d.throttleLimited && !d.pitchRaised, "N11", "at Mach 0.575 the throttle ceiling is 0.5 (linear fade)");
            MavPilotCommand at = MavF16NescMachGovernor.Apply(full, 0.6f, s, out d);
            Check(at.throttle01 == 0f && !d.pitchRaised && !d.beyondModelMach, "N11", "at Mach 0.60 the throttle is idle and the pitch is not yet raised");
            MavPilotCommand over = MavF16NescMachGovernor.Apply(full, 0.61f, s, out d);
            Check(Math.Abs(over.pitch - 0.15f) < 1e-5 && d.pitchRaised && d.beyondModelMach && over.roll == full.roll && over.yaw == full.yaw,
                "N11", "at Mach 0.61 the pitch is raised to 0.15 (nose-up), roll and yaw untouched, flagged beyond the model");
            MavPilotCommand far = MavF16NescMachGovernor.Apply(full, 0.9f, s, out d);
            Check(Math.Abs(far.pitch - 0.3f) < 1e-6, "N11", "the nose-up demand is capped at 0.3 stick");
            MavPilotCommand pulled = MavF16NescMachGovernor.Apply(new MavPilotCommand { pitch = 0.8f, throttle01 = 0.2f }, 0.62f, s, out d);
            Check(pulled.pitch == 0.8f && pulled.throttle01 == 0f, "N11", "a stronger pilot pull is kept; the governor never lowers nose-up demand");
            bool neverRaises = true, continuous = true;
            float prev = MavF16NescMachGovernor.ThrottleCeiling(0f, s);
            for (int i = 1; i <= 1000; i++)
            {
                float m = i * 0.001f;
                float c = MavF16NescMachGovernor.ThrottleCeiling(m, s);
                if (Math.Abs(c - prev) > 0.03f) continuous = false;
                prev = c;
                for (int k = 0; k <= 10; k++)
                {
                    MavPilotCommand o = MavF16NescMachGovernor.Apply(new MavPilotCommand { throttle01 = k * 0.1f }, m, s, out d);
                    if (o.throttle01 > k * 0.1f + 1e-7f) neverRaises = false;
                }
            }
            Check(neverRaises && continuous, "N11", "over Mach 0..1 the throttle is never raised above the pilot's and the ceiling is continuous");
        }

        // ------------------------------------------------------------------ [N12]

        private static void PilotLawEquivalence()
        {
            report.AppendLine();
            report.AppendLine("[N12] The NESC pilot law == MavF16ControlLawV01.Compute below the governor band (V01 unchanged)");
            List<GameObject> created = new List<GameObject>();
            try
            {
                GameObject go = new GameObject("n12-law");
                go.hideFlags = HideFlags.HideAndDontSave;
                created.Add(go);
                MavF16NescPilotControlLaw law = go.AddComponent<MavF16NescPilotControlLaw>();
                law.ResetLawState();
                F16.MavF16ControlLawState v01State = F16.MavF16ControlLawState.Zero;
                MavControlSurfaceLimits limits = MavF16NescTrimReference.NescSurfaceLimits();
                MavFlightDynamicsProfile profile = new MavFlightDynamicsProfile { controlSurfaceLimits = limits };
                System.Random rng = new System.Random(1212);
                bool identical = true;
                for (int n = 0; n < 400; n++)
                {
                    MavFlightState s = new MavFlightState
                    {
                        trueAirspeedMps = (float)(90 + 80 * rng.NextDouble()),
                        mach = (float)(0.2 + 0.34 * rng.NextDouble()),
                        dynamicPressurePa = (float)(5000 + 20000 * rng.NextDouble()),
                        alphaRad = (float)((-5 + 25 * rng.NextDouble()) * Math.PI / 180.0),
                        betaRad = (float)((-5 + 10 * rng.NextDouble()) * Math.PI / 180.0),
                        aeroBodyRatesRadSec = new Vector3((float)(-1 + 2 * rng.NextDouble()), (float)(-0.5 + rng.NextDouble()), (float)(-0.3 + 0.6 * rng.NextDouble()))
                    };
                    MavPilotCommand c = new MavPilotCommand
                    {
                        pitch = (float)(-1 + 2 * rng.NextDouble()), roll = (float)(-1 + 2 * rng.NextDouble()),
                        yaw = (float)(-1 + 2 * rng.NextDouble()), throttle01 = (float)rng.NextDouble()
                    };
                    MavControlInput a = law.Evaluate(s, new MavAtmosphereSample(), c, profile, 0.02f);
                    F16.MavF16ControlLawDebug dbg;
                    MavControlInput b = F16.MavF16ControlLawV01.Compute(c, s, limits, F16.MavF16ControlLawGains.Default,
                        MavAngleOfAttackLimiterSettings.Default, MavLoadFactorLimiterSettings.Default, MavRollRateLimiterSettings.Default,
                        ref v01State, 0.02f, out dbg);
                    identical &= a.elevatorDeg == b.elevatorDeg && a.aileronDeg == b.aileronDeg && a.rudderDeg == b.rudderDeg && a.throttle01 == b.throttle01;
                }
                Check(identical, "N12", "400 consecutive steps (state carried): surfaces and throttle bit-identical to V01 with the default gains");

                law.PresetTrimElevator(-3.23f);
                MavFlightState level = new MavFlightState { trueAirspeedMps = 172f, mach = 0.51f, dynamicPressurePa = 13444f };
                MavControlInput first = law.Evaluate(level, new MavAtmosphereSample(), MavPilotCommand.Neutral, profile, 0.02f);
                Check(Math.Abs(first.elevatorDeg - (-3.23f)) < 1e-4, "N12", "PresetTrimElevator(-3.23) gives -3.23 deg on the first neutral-stick step (got "
                    + first.elevatorDeg.ToString("F4", CultureInfo.InvariantCulture) + ")");
            }
            finally
            {
                DestroyAll(created);
            }
        }

        private static string Short(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Length <= 140 ? s : s.Substring(0, 140) + "...";
        }

        // ------------------------------------------------------------------ helpers

        private static string ResolvePath()
        {
            string[] args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == CommandLineArgument)
                    return args[i + 1];
            return System.Environment.GetEnvironmentVariable(EnvironmentVariable);
        }

        private static string Sha256(byte[] bytes)
        {
            using (SHA256 h = SHA256.Create())
            {
                byte[] d = h.ComputeHash(bytes);
                StringBuilder sb = new StringBuilder(64);
                foreach (byte b in d) sb.Append(b.ToString("x2"));
                return sb.ToString();
            }
        }

        private static string E(double v)
        {
            return v.ToString("0.###E+0", CultureInfo.InvariantCulture);
        }

        private static string F(double v)
        {
            return v.ToString("F5", CultureInfo.InvariantCulture);
        }

        private static void Check(bool ok, string tag, string message)
        {
            if (ok) passed++; else failed++;
            report.AppendLine("  " + (ok ? "PASS" : "FAIL") + " [" + tag + "] " + message);
        }
    }
}
#endif
