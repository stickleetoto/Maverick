using System;

namespace MaverickFresh.FlightDynamics.F16Nesc
{
    /// <summary>Six NESC F-16 aerodynamic coefficients in double precision, conventional body axes.</summary>
    [Serializable]
    public struct MavF16NescCoefficients
    {
        public double cx;
        public double cy;
        public double cz;
        public double cl;
        public double cm;
        public double cn;
    }

    /// <summary>Which NESC table inputs were held at a table edge on the last evaluation.</summary>
    [Serializable]
    public struct MavF16NescEdgeHolds
    {
        public bool alpha;
        public bool beta;
        public bool elevator;

        public bool Any
        {
            get { return alpha || beta || elevator; }
        }
    }

    /// <summary>
    /// The NASA NESC F-16 aerodynamic model (F16_aero.dml, ANSI/AIAA S-119) as plain double-precision
    /// code, over the frozen tables in <see cref="MavF16NescTables"/>.
    ///
    /// The buildup is the DAVE-ML file's, term for term (variable names in brackets):
    ///   [del] = el/25, [dail] = ail/20, [drdr] = rdr/30
    ///   [cxt] = CX(el, alpha)                          [cy0] = -0.02*beta + 0.021*dail + 0.086*drdr
    ///   [czt] = CZ0(alpha)                             [cz1] = czt*(1 - (beta/rtd)^2) - 0.19*del
    ///   [clt] = +/-|Cl0|(|beta|, alpha), sign of beta  [cnt] = +/-|Cn0|(|beta|, alpha), sign of beta
    ///   [cl1] = clt + dlda(beta,alpha)*dail + dldr(beta,alpha)*drdr
    ///   [cn1] = cnt + dnda(beta,alpha)*dail + dndr(beta,alpha)*drdr
    ///   [cmt] = CM0(el, alpha)
    ///   [b2v] = bspan/(2 vt), [cq2v] = cbar*q/(2 vt), vt floored at 0.1 ft/s (the file's minValue)
    ///   CX = cxt + cq2v*cxq          CY = cy0 + b2v*(cyp*p + cyr*r)     CZ = cz1 + cq2v*czq
    ///   Cl = cl1 + b2v*(clp*p + clr*r)   Cm = cmt + cq2v*cmq             Cn = cn1 + b2v*(cnp*p + cnr*r)
    /// Every table input is held at the table's edge (extrapolate="neither"). rtd is the file's own
    /// 180/3.14159265.
    ///
    /// The DML returns moments about the moment reference centre (MRC, 35 % MAC). They are transferred
    /// to the centre of mass here, outside the tables, as r x F with the CG at <c>xcgFraction</c> of the
    /// MAC (aft positive) and no lateral or vertical offset:
    ///   Cm_cg = Cm_mrc + (0.35 - xcg)*CZ,   Cn_cg = Cn_mrc - (0.35 - xcg)*(cbar/bspan)*CY,   Cl unchanged.
    ///
    /// Pure: no Unity objects, no state.
    /// </summary>
    public static class MavF16NescAero
    {
        public const double MomentReferenceFraction = MavF16NescTables.MomentReferencePercentMac / 100.0;
        public const double MinimumAirspeedFtS = 0.1;

        /// <summary>
        /// Evaluates the NESC aerodynamic model.
        /// </summary>
        /// <param name="vtFtS">True airspeed, ft/s.</param>
        /// <param name="alphaDeg">Angle of attack, deg.</param>
        /// <param name="betaDeg">Sideslip, deg (wind in right ear positive).</param>
        /// <param name="pRadS">Body roll rate, rad/s.</param>
        /// <param name="qRadS">Body pitch rate, rad/s.</param>
        /// <param name="rRadS">Body yaw rate, rad/s.</param>
        /// <param name="elevatorDeg">Elevator, deg, trailing edge down positive.</param>
        /// <param name="aileronDeg">Aileron, deg, positive rolls left.</param>
        /// <param name="rudderDeg">Rudder, deg, trailing edge left positive.</param>
        /// <param name="xcgFraction">CG position as a fraction of the MAC (0.35 returns the MRC values unchanged).</param>
        /// <param name="aboutMrc">Coefficients about the moment reference centre, as the DML outputs them.</param>
        /// <param name="aboutCg">Coefficients with the moments transferred to the CG.</param>
        /// <param name="holds">Which inputs were held at a table edge.</param>
        public static void Evaluate(
            double vtFtS, double alphaDeg, double betaDeg,
            double pRadS, double qRadS, double rRadS,
            double elevatorDeg, double aileronDeg, double rudderDeg,
            double xcgFraction,
            out MavF16NescCoefficients aboutMrc,
            out MavF16NescCoefficients aboutCg,
            out MavF16NescEdgeHolds holds)
        {
            double[] alphaBp = MavF16NescTables.Alpha1Deg;
            double[] absBetaBp = MavF16NescTables.Beta1AbsDeg;
            double[] betaBp = MavF16NescTables.Beta2Deg;
            double[] elBp = MavF16NescTables.De1Deg;

            holds = new MavF16NescEdgeHolds();
            holds.alpha = OutsideRange(alphaDeg, alphaBp);
            holds.beta = OutsideRange(betaDeg, betaBp);
            holds.elevator = OutsideRange(elevatorDeg, elBp);

            double vt = Math.Max(MinimumAirspeedFtS, vtFtS);
            double rtd = MavF16NescTables.Rtd;

            double del = elevatorDeg / 25.0;
            double dail = aileronDeg / 20.0;
            double drdr = rudderDeg / 30.0;

            double cxt = Lookup2(MavF16NescTables.Cx, elBp, elevatorDeg, alphaBp, alphaDeg);
            double cy0 = -0.02 * betaDeg + 0.021 * dail + 0.086 * drdr;
            double czt = Lookup1(MavF16NescTables.Cz0, alphaBp, alphaDeg);
            double betaOverRtd = betaDeg / rtd;
            double cz1 = czt * (1.0 - betaOverRtd * betaOverRtd) + (-0.19) * del;

            double absBeta = Math.Abs(betaDeg);
            double absCl0 = Lookup2(MavF16NescTables.Cl0Abs, absBetaBp, absBeta, alphaBp, alphaDeg);
            double absCn0 = Lookup2(MavF16NescTables.Cn0Abs, absBetaBp, absBeta, alphaBp, alphaDeg);
            double clt = betaDeg < 0.0 ? -absCl0 : absCl0;
            double cnt = betaDeg < 0.0 ? -absCn0 : absCn0;

            double cl1 = clt
                + Lookup2(MavF16NescTables.Dlda, betaBp, betaDeg, alphaBp, alphaDeg) * dail
                + Lookup2(MavF16NescTables.Dldr, betaBp, betaDeg, alphaBp, alphaDeg) * drdr;
            double cn1 = cnt
                + Lookup2(MavF16NescTables.Dnda, betaBp, betaDeg, alphaBp, alphaDeg) * dail
                + Lookup2(MavF16NescTables.Dndr, betaBp, betaDeg, alphaBp, alphaDeg) * drdr;
            double cmt = Lookup2(MavF16NescTables.Cm0, elBp, elevatorDeg, alphaBp, alphaDeg);

            double tvt = 2.0 * vt;
            double b2v = MavF16NescTables.BspanFt / tvt;
            double cq2v = MavF16NescTables.CbarFt * (qRadS / tvt);

            double cxq = Lookup1(MavF16NescTables.Cxq, alphaBp, alphaDeg);
            double cyr = Lookup1(MavF16NescTables.Cyr, alphaBp, alphaDeg);
            double cyp = Lookup1(MavF16NescTables.Cyp, alphaBp, alphaDeg);
            double czq = Lookup1(MavF16NescTables.Czq, alphaBp, alphaDeg);
            double clr = Lookup1(MavF16NescTables.Clr, alphaBp, alphaDeg);
            double clp = Lookup1(MavF16NescTables.Clp, alphaBp, alphaDeg);
            double cmq = Lookup1(MavF16NescTables.Cmq, alphaBp, alphaDeg);
            double cnr = Lookup1(MavF16NescTables.Cnr, alphaBp, alphaDeg);
            double cnp = Lookup1(MavF16NescTables.Cnp, alphaBp, alphaDeg);

            aboutMrc = new MavF16NescCoefficients();
            aboutMrc.cx = cxt + cq2v * cxq;
            aboutMrc.cy = cy0 + b2v * (cyp * pRadS + cyr * rRadS);
            aboutMrc.cz = cz1 + cq2v * czq;
            aboutMrc.cl = cl1 + b2v * (clp * pRadS + clr * rRadS);
            aboutMrc.cm = cmt + cq2v * cmq;
            aboutMrc.cn = cn1 + b2v * (cnp * pRadS + cnr * rRadS);

            aboutCg = TransferToCg(aboutMrc, xcgFraction);
        }

        /// <summary>
        /// Moment transfer from the MRC (35 % MAC) to a CG at <paramref name="xcgFraction"/> of the MAC,
        /// as r x F with r_MRC-from-CG = ((xcg - 0.35)*cbar, 0, 0) in body axes (x forward).
        /// </summary>
        public static MavF16NescCoefficients TransferToCg(MavF16NescCoefficients mrc, double xcgFraction)
        {
            double arm = MomentReferenceFraction - xcgFraction;
            MavF16NescCoefficients cg = mrc;
            cg.cm = mrc.cm + arm * mrc.cz;
            cg.cn = mrc.cn - arm * (MavF16NescTables.CbarFt / MavF16NescTables.BspanFt) * mrc.cy;
            return cg;
        }

        /// <summary>1-D linear interpolation, held at the edges.</summary>
        public static double Lookup1(double[] table, double[] bp, double x)
        {
            int i;
            double t;
            Locate(bp, x, out i, out t);
            return table[i] + t * (table[i + 1] - table[i]);
        }

        /// <summary>
        /// 2-D bilinear interpolation, held at the edges. <paramref name="table"/> is flattened with the
        /// SECOND breakpoint set varying fastest (DAVE-ML order).
        /// </summary>
        public static double Lookup2(double[] table, double[] bp1, double x1, double[] bp2, double x2)
        {
            int i, j;
            double t, u;
            Locate(bp1, x1, out i, out t);
            Locate(bp2, x2, out j, out u);
            int n2 = bp2.Length;
            double v00 = table[i * n2 + j];
            double v01 = table[i * n2 + j + 1];
            double v10 = table[(i + 1) * n2 + j];
            double v11 = table[(i + 1) * n2 + j + 1];
            double a = v00 + u * (v01 - v00);
            double b = v10 + u * (v11 - v10);
            return a + t * (b - a);
        }

        /// <summary>Finds the interval and fraction for x, clamping x into the breakpoint range.</summary>
        public static void Locate(double[] bp, double x, out int index, out double fraction)
        {
            int last = bp.Length - 1;
            if (double.IsNaN(x) || x <= bp[0])
            {
                index = 0;
                fraction = 0.0;
                return;
            }

            if (x >= bp[last])
            {
                index = last - 1;
                fraction = 1.0;
                return;
            }

            int k = 0;
            while (k < last - 1 && x >= bp[k + 1])
                k++;
            index = k;
            fraction = (x - bp[k]) / (bp[k + 1] - bp[k]);
        }

        private static bool OutsideRange(double x, double[] bp)
        {
            return x < bp[0] || x > bp[bp.Length - 1];
        }
    }
}
