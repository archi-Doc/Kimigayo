// Copyright (c) All contributors. All rights reserved. Licensed under the MIT license.

using System.Text.RegularExpressions;
using Xunit;

namespace XunitTest;

// A region's lower bounds that are meets (SPEC 15.3.6, 15.6.5; PLAN G2199): the exclusion's walk below a region and the candidate that the same
// bounds form, each reading with its twin (the `cf-` rows), as two walks read them and only these rows hold them to one answer.
public partial class LocalRegionInferenceTest
{
    // SPEC 15.3.6, 15.6.5 ("a meet with an operand that has no choice gives none"): what u.s, which may be no bound of x.s, leads to below v.s. A meet
    // there is an end where every operand has a choice: none where one has no candidate and no end below it, by its upper row (mqf, mqt; i-mkf
    // its variable invariant), its lower one (mkf, mkc), through a second region (v2mk, xchn), another meet (xnest) or the region asked (xself, xlate, xtwo, xupl);
    // u.s is then no bound and x.s = z (-z), else x.s = u.s (-u). A `let` region without a candidate is an end and the way leads on below it
    // (leta, letm, mnna, i-leta). An invariant region is read by its upper bounds where one of them names neither its cycle (bself: each operand
    // of a meet is one) nor itself; a `let` region on a later use's cycle is another variable, so it bounds it (blb).
    // Labels: `artifacts/units/g2199/u4/review-m/labels.tsv`, `rs-6a/c3-3/review-1219/labels_{a,b}.tsv`, `g2199/u1/review-r7/labels.md`.
    [Theory]
    [InlineData("e-mkf-z", "C x, let D u, C v, C k", "v.s > u.s; v.s > (k.s and a1); x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("e-mkf-u", "C x, let D u, C v, C k", "v.s > u.s; v.s > (k.s and a1); x.s > u.s", "x.s", "u.s", false)]
    [InlineData("e-mqf-z", "C x, let D u, C v, D q", "v.s > u.s; v.s > (q.s and a1); x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("e-mqf-u", "C x, let D u, C v, D q", "v.s > u.s; v.s > (q.s and a1); x.s > u.s", "x.s", "u.s", false)]
    [InlineData("e-mqt-z", "C x, let D u, C v, D q, D t = a1", "v.s > u.s; v.s > (q.s and t.s); x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("e-mqt-u", "C x, let D u, C v, D q, D t = a1", "v.s > u.s; v.s > (q.s and t.s); x.s > u.s", "x.s", "u.s", false)]
    [InlineData("e-mkc-z", "C x, let D u, C v, C k, C c", "v.s > u.s; c.s > a1; v.s > (k.s and c.s); x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("e-mkc-u", "C x, let D u, C v, C k, C c", "v.s > u.s; c.s > a1; v.s > (k.s and c.s); x.s > u.s", "x.s", "u.s", false)]
    [InlineData("e-v2mk-z", "C x, let D u, C v, C c, C k", "v.s > u.s; v.s > c.s; c.s > (k.s and a1); x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("e-v2mk-u", "C x, let D u, C v, C c, C k", "v.s > u.s; v.s > c.s; c.s > (k.s and a1); x.s > u.s", "x.s", "u.s", false)]
    [InlineData("e-mnck-z", "C x, let D u, C v, let D n, C c, C k", "v.s > u.s; c.s > (k.s and a1); v.s > (n.s and c.s); x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("e-mnck-u", "C x, let D u, C v, let D n, C c, C k", "v.s > u.s; c.s > (k.s and a1); v.s > (n.s and c.s); x.s > u.s", "x.s", "u.s", false)]
    [InlineData("e-leta-z", "C x, let D u, C v, let D n", "v.s > u.s; v.s > n.s; n.s > a1; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("e-leta-u", "C x, let D u, C v, let D n", "v.s > u.s; v.s > n.s; n.s > a1; x.s > u.s", "x.s", "u.s", false)]
    [InlineData("e-letm-z", "C x, let D u, C v, let D n", "v.s > u.s; v.s > n.s; n.s > (a1 and a2); x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("e-letm-u", "C x, let D u, C v, let D n", "v.s > u.s; v.s > n.s; n.s > (a1 and a2); x.s > u.s", "x.s", "u.s", false)]
    [InlineData("e-mnna-z", "C x, let D u, C v, let D n, let D n2", "v.s > u.s; v.s > (n.s and n2.s); n.s > a1; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("e-mnna-u", "C x, let D u, C v, let D n, let D n2", "v.s > u.s; v.s > (n.s and n2.s); n.s > a1; x.s > u.s", "x.s", "u.s", false)]
    [InlineData("i-mkf-z", "C x, let D u, V v, C k", "v.s > u.s; v.s > (k.s and a1); x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("i-mkf-u", "C x, let D u, V v, C k", "v.s > u.s; v.s > (k.s and a1); x.s > u.s", "x.s", "u.s", false)]
    [InlineData("i-leta-z", "C x, let D u, V v, let D n", "v.s > u.s; v.s > n.s; n.s > a1; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("i-leta-u", "C x, let D u, V v, let D n", "v.s > u.s; v.s > n.s; n.s > a1; x.s > u.s", "x.s", "u.s", false)]
    [InlineData("xone-z", "C x, let D u, C v, D q, C k", "q.s > a1; v.s > (q.s and k.s); v.s > u.s; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("xone-u", "C x, let D u, C v, D q, C k", "q.s > a1; v.s > (q.s and k.s); v.s > u.s; x.s > u.s", "x.s", "u.s", false)]
    [InlineData("xself-z", "C x, let D u, let D n, C v, D t", "v.s > n.s; v.s > t.s; v.s > (t.s and a1); v.s > u.s; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("xself-u", "C x, let D u, let D n, C v, D t", "v.s > n.s; v.s > t.s; v.s > (t.s and a1); v.s > u.s; x.s > u.s", "x.s", "u.s", false)]
    [InlineData("xlate-z", "C x, let D u, C v, C k, let D n", "k.s > n.s; v.s > (k.s and a1); v.s > u.s; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("xlate-u", "C x, let D u, C v, C k, let D n", "k.s > n.s; v.s > (k.s and a1); v.s > u.s; x.s > u.s", "x.s", "u.s", false)]
    [InlineData("xtwo-z", "C x, let D u, C v, let D n, let D n2, C k", "k.s > n.s; k.s > n2.s; v.s > (k.s and a1); v.s > u.s; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("xtwo-u", "C x, let D u, C v, let D n, let D n2, C k", "k.s > n.s; k.s > n2.s; v.s > (k.s and a1); v.s > u.s; x.s > u.s", "x.s", "u.s", false)]
    [InlineData("xupl-z", "C x, let D u, C v, D q, let D n", "n.s > q.s; v.s > (q.s and a1); v.s > u.s; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("xupl-u", "C x, let D u, C v, D q, let D n", "n.s > q.s; v.s > (q.s and a1); v.s > u.s; x.s > u.s", "x.s", "u.s", false)]
    [InlineData("xchn-z", "C x, let D u, C v, C c, C k", "v.s > c.s; c.s > (k.s and a1); v.s > u.s; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("xchn-u", "C x, let D u, C v, C c, C k", "v.s > c.s; c.s > (k.s and a1); v.s > u.s; x.s > u.s", "x.s", "u.s", false)]
    [InlineData("xnest-z", "C x, let D u, C v, D q, C k", "q.s > (k.s and a1); v.s > (q.s and z2); v.s > u.s; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("xnest-u", "C x, let D u, C v, D q, C k", "q.s > (k.s and a1); v.s > (q.s and z2); v.s > u.s; x.s > u.s", "x.s", "u.s", false)]
    [InlineData("bself-u-i", "C x, let D u, V v", "(v.s and a1) > v.s; v.s > u.s; x.s > u.s", "x.s", "u.s", false)]
    [InlineData("bself-z-v", "C x, let D u, V v", "(v.s and a1) > v.s; v.s > u.s; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("blb-z-v", "C x, let D u, let D u0, V v", "u0.s > v.s; v.s > u0.s; v.s > a1; v.s > u.s; x.s > u.s; x.s > z", "x.s", "z", true)]
    [InlineData("blb-u-i", "C x, let D u, let D u0, V v", "u0.s > v.s; v.s > u0.s; v.s > a1; v.s > u.s; x.s > u.s", "x.s", "u.s", false)]
    public void AMeetBelowARegionIsAnEndWhereEveryOperandHasAChoice(string form, string locals, string relations, string region, string reader, bool valid)
        => AssertLowerMeets(form, locals, relations, region, reader, valid);

    // SPEC 15.3.6, 15.6.5: the candidate of v.s for the same bounds: the meet gives none, so v.s has only its other bound (-w, cf-x*) or none (-a).
    [Theory]
    [InlineData("cf-mkf-a", "C v, C k", "v.s > (k.s and a1)", "v.s", "a1", false)]
    [InlineData("cf-mkf-w", "C v, C k", "v.s > (k.s and a1); v.s > z", "v.s", "z", true)]
    [InlineData("cf-mqf-a", "C v, D q", "v.s > (q.s and a1)", "v.s", "a1", false)]
    [InlineData("cf-mqf-w", "C v, D q", "v.s > (q.s and a1); v.s > z", "v.s", "z", true)]
    [InlineData("cf-mqt-a", "C v, D q, D t = a1", "v.s > (q.s and t.s)", "v.s", "a1", false)]
    [InlineData("cf-mqt-w", "C v, D q, D t = a1", "v.s > (q.s and t.s); v.s > z", "v.s", "z", true)]
    [InlineData("cf-mkc-a", "C v, C k, C c", "c.s > a1; v.s > (k.s and c.s)", "v.s", "a1", false)]
    [InlineData("cf-mkc-w", "C v, C k, C c", "c.s > a1; v.s > (k.s and c.s); v.s > z", "v.s", "z", true)]
    [InlineData("cf-v2mk-a", "C v, C c, C k", "v.s > c.s; c.s > (k.s and a1)", "v.s", "a1", false)]
    [InlineData("cf-v2mk-w", "C v, C c, C k", "v.s > c.s; c.s > (k.s and a1); v.s > z", "v.s", "z", true)]
    [InlineData("cf-mnck-a", "C v, let D n, C c, C k", "c.s > (k.s and a1); v.s > (n.s and c.s)", "v.s", "a1", false)]
    [InlineData("cf-mnck-w", "C v, let D n, C c, C k", "c.s > (k.s and a1); v.s > (n.s and c.s); v.s > z", "v.s", "z", true)]
    [InlineData("cf-leta-a", "C v, let D n", "v.s > n.s; n.s > a1", "v.s", "a1", true)]
    [InlineData("cf-mnna-a", "C v, let D n, let D n2", "v.s > (n.s and n2.s); n.s > a1", "v.s", "a1", false)]
    [InlineData("cf-xself", "C v, D t, let D n", "v.s > t.s; v.s > (t.s and a1); v.s > z", "v.s", "z", true)]
    [InlineData("cf-xlate", "C v, C k, let D n", "k.s > n.s; v.s > (k.s and a1); v.s > z", "v.s", "z", true)]
    [InlineData("cf-xtwo", "C v, let D n, let D n2, C k", "k.s > n.s; k.s > n2.s; v.s > (k.s and a1); v.s > z", "v.s", "z", true)]
    [InlineData("cf-xupl", "C v, D q, let D n", "n.s > q.s; v.s > (q.s and a1); v.s > z", "v.s", "z", true)]
    public void TheCandidateReadsAMeetBelowAsTheExclusionDoes(string form, string locals, string relations, string region, string reader, bool valid)
        => AssertLowerMeets(form, locals, relations, region, reader, valid);

    // SPEC 15.3.6 ("At each variable reached, apply that variable's own row in turn. If no fixed or finite Origin ... is reached, the variable has no
    // candidate"), 15.6.5: an operand v.s without a candidate gives what its chains reach, whatever its own row: upper bounds that lead to a
    // variable without one (hop*, ustlh) or to a later `let` region that reaches nothing (ustl), an invariant one's (inu; inus: its lower
    // candidate, a `let` region), in one case only (hopb, ringb), or a `let` region that one case leaves out (bndz); one with a candidate gives
    // that (ust, usth, oringw), but its own ends too on x.s's reading cycle, in each case that gives it others (bndc2). The chain may lead back to x.s or v.s itself, whose bounds are being read: that gives nothing (oring*), and the
    // reading ends, in a ring through a `let` region without a candidate as in any other, whichever region is asked first (oringl*; `region-solution/land1/front/crash/crash.md`). The same choices are the region's ceiling: k.s, above v.s in every case (folu; through v2.s, folu2) or in one (foluc), with two unordered
    // lower bounds, and the upper bounds of an open call's region without a source (cao; another one in one case, cav). A meet each operand of which is a
    // `let` region that takes no part takes none (all-ty), before x in declaration order it does (early2). Labels: `artifacts/units/rs-6a/c3-3/review-1219/labels_{a,b}.tsv`, `g2199/u1/chain/labels-ring.tsv`,
    // `g2199/u1/review-r7/c4/labels-c4.md`, `rs-6a/c3-3r/labels.md`.
    [Theory]
    [InlineData("hopk-i", "C x, D v, C k", "k.s > v.s; x.s > (v.s and y)", "x.s", "y", false)]
    [InlineData("hopz-v", "C x, D v, D w0", "w0.s > v.s; v.s > z; x.s > (v.s and y)", "x.s", "z", true)]
    [InlineData("hopz-i", "C x, D v, D w0", "w0.s > v.s; v.s > z; x.s > (v.s and y)", "x.s", "a1", false)]
    [InlineData("hopd-v", "C x, D v, D w0", "w0.s > v.s; x.s > (v.s and y); x.s > z", "x.s", "z", true)]
    [InlineData("hopb-i", "C x, D v, D w0", "w0.s > v.s; v.s > z; s: v.s > a1; x.s > (v.s and y)", "x.s", "z", false)]
    [InlineData("hopb-v", "C x, D v, D w0", "w0.s > v.s; v.s > z; s: v.s > a1; x.s > (v.s and y); origin z outlives a1", "x.s", "z", true)]
    [InlineData("inu-v", "C x, V v, D q", "q.s > v.s; v.s > a1; x.s > (v.s and y)", "x.s", "a1", true)]
    [InlineData("inu-i", "C x, V v, D q", "q.s > v.s; v.s > a1; x.s > (v.s and y)", "x.s", "z", false)]
    [InlineData("ust-i", "C x, let D u, D v", "u.s > v.s; x.s > (v.s and y)", "x.s", "y", false)]
    [InlineData("ustl-i", "C x, D v, let D u", "u.s > v.s; x.s > (v.s and y)", "x.s", "y", false)]
    [InlineData("ustlh-i", "C x, D v, D w0, let D u", "w0.s > v.s; u.s > w0.s; x.s > (v.s and y)", "x.s", "y", false)]
    [InlineData("usth-i", "C x, let D u, D w0, D v", "w0.s > v.s; u.s > w0.s; x.s > (v.s and y)", "x.s", "y", false)]
    [InlineData("oring-i", "C x, D v, C p", "v.s > (p.s and a1); p.s > (x.s and z); x.s > (v.s and y)", "x.s", "y", false)]
    [InlineData("oring-v", "C x, D v, C p", "p.s > b1; v.s > (p.s and a1); p.s > (x.s and z); x.s > (v.s and y)", "x.s", "y", true)]
    [InlineData("oringh-i", "C x, D v, D w0, C p", "w0.s > v.s; v.s > (p.s and a1); p.s > (x.s and z); x.s > (v.s and y)", "x.s", "y", false)]
    [InlineData("oringh-v", "C x, D v, D w0, C p", "w0.s > v.s; p.s > b1; v.s > (p.s and a1); p.s > (x.s and z); x.s > (v.s and y)", "x.s", "y", true)]
    [InlineData("oring2-i", "C x, D v, D t", "v.s > (t.s and a1); t.s > (v.s and z); x.s > (v.s and y)", "x.s", "y", false)]
    [InlineData("oring2-v", "C x, D v, D t", "t.s > b1; v.s > (t.s and a1); t.s > (v.s and z); x.s > (v.s and y)", "x.s", "y", true)]
    [InlineData("ringb-i", "C x, D v, C p", "s: p.s > b1; v.s > (p.s and a1); p.s > (x.s and z); x.s > (v.s and y)", "x.s", "y", false)]
    [InlineData("bndz-i", "C x, D v0, let D u, D v", "u.s > v.s; s: v.s > v0.s; s: v0.s > v.s; r: v.s > a1; s: x.s > (v.s and a2); x.s > z", "x.s", "z", false)]
    [InlineData("bndz-v", "C x, D v0, let D u, D v", "u.s > v.s; s: v.s > v0.s; s: v0.s > v.s; r: v.s > a1; s: x.s > (v.s and a2); x.s > z; origin z outlives a1", "x.s", "z", true)]
    [InlineData("bndc2-i", "C x, D v, C p", "a1 > v.s; p.s > v.s; p.s > (x.s and a1); s: v.s > a2; x.s > (v.s and a2); x.s > z; origin a1 outlives a2", "x.s", "z", false)]
    [InlineData("bndc2-v", "C x, D v, C p", "a1 > v.s; p.s > v.s; p.s > (x.s and a1); s: v.s > a2; x.s > (v.s and a2); x.s > z; origin a1 outlives a2; origin z outlives a2", "x.s", "z", true)]
    [InlineData("all-ty-v", "C x, let D t, let D u", "x.s > (t.s and u.s); x.s > z", "x.s", "z", true)]
    [InlineData("all-ty2-v", "C x, let D t, let D u", "x.s > (t.s and u.s); x.s > z; u.s > a1", "x.s", "z", true)]
    [InlineData("early2-v", "let D t, let D u, C x", "x.s > (t.s and u.s); x.s > z", "x.s", "z", true)]
    [InlineData("oringw-v", "C x, D v, D w0", "w0.s > v.s; a1 > w0.s; v.s > (x.s and b1); x.s > (v.s and y)", "x.s", "a1", true)]
    [InlineData("inus2-i", "C x, let D u, V v, D q", "q.s > v.s; v.s > u.s; x.s > (v.s and y)", "x.s", "y", false)]
    [InlineData("inus-i", "C x, let D u, V v, D q", "q.s > v.s; v.s > u.s; x.s > (v.s and y)", "x.s", "z", false)]
    [InlineData("folu-v", "C x, D v, C k", "k.s > v.s; k.s > z; k.s > a1; x.s > (v.s and y)", "x.s", "y", true)]
    [InlineData("folu-i", "C x, D v, C k", "k.s > v.s; k.s > z; k.s > a1; x.s > (v.s and y)", "x.s", "z", false)]
    [InlineData("folu2-v", "C x, D v, D v2, C k", "v2.s > v.s; k.s > v2.s; k.s > z; k.s > a1; x.s > (v.s and y)", "x.s", "y", true)]
    [InlineData("folu2-i", "C x, D v, D v2, C k", "v2.s > v.s; k.s > v2.s; k.s > z; k.s > a1; x.s > (v.s and y)", "x.s", "z", false)]
    [InlineData("foluc-v", "C x, D v, C k", "s: k.s > v.s; k.s > z; k.s > a1; x.s > (v.s and y); x.s > y", "x.s", "y", true)]
    [InlineData("foluc-i", "C x, D v, C k", "s: k.s > v.s; k.s > z; k.s > a1; x.s > (v.s and y)", "x.s", "y", false)]
    [InlineData("oringl-i", "let D l, C x, C v", "x.s > (z and l.s); v.s > (z and x.s); l.s > (z and v.s)", "x.s", "z", false)]
    [InlineData("oringls-i", "let D l, C v, C x", "l.s > (z and v.s); v.s > (z and x.s); x.s > (z and l.s)", "x.s", "z", false)]
    [InlineData("oringlo-v", "let D l, C x, C v", "v.s > b1; x.s > (z and l.s); v.s > (z and x.s); l.s > (z and v.s)", "x.s", "z", true)]
    [InlineData("oringlo-i", "let D l, C x, C v", "v.s > b1; x.s > (z and l.s); v.s > (z and x.s); l.s > (z and v.s)", "x.s", "y", false)]
    [InlineData("oringlos-v", "let D l, C v, C x", "l.s > (z and v.s); v.s > (z and x.s); x.s > (z and l.s); v.s > b1", "x.s", "z", true)]
    [InlineData("oringlos-i", "let D l, C v, C x", "l.s > (z and v.s); v.s > (z and x.s); x.s > (z and l.s); v.s > b1", "x.s", "y", false)]
    [InlineData("cao-v", "C x, G t", "z > lt; x.s > (lt and y)", "x.s", "z", true)]
    [InlineData("cao-i", "C x, G t", "z > lt; x.s > (lt and y)", "x.s", "a1", false)]
    [InlineData("cav-v", "C x, G t", "z > lt; s: a1 > lt; x.s > (lt and y)", "x.s", "z", true)]
    [InlineData("cav-i", "C x, G t", "z > lt; s: a1 > lt; x.s > (lt and y)", "x.s", "a1", false)]
    public void AnOperandWithoutACandidateGivesWhatItsChainsReach(string form, string locals, string relations, string region, string reader, bool valid)
        => AssertLowerMeets(form, locals, relations, region, reader, valid);

    // SPEC 15.3.6 ("followed without passing that other"; the Middle's ruling of 12-19 12:18): that other is the variable that the bound is recorded on,
    // in each case the one it is there, never chosen by declaration order (O-818). u.s, recorded on b.s, reaches nothing but b.s, which a.s joins
    // only where s is a borrow: it is no bound in either case, whichever of a.s, b.s and c.s is declared first, so b.s = z.
    // Labels: `artifacts/units/g2199/u4/review-m/m-ruling-that-other.md`, `labels-c4.tsv`; the -i twins: z outlives a1 is not proven.
    [Theory]
    [InlineData("mini-abu-v", "D a, D b, let D u", "s: a.s > b.s; s: b.s > a.s; z > b.s; u.s > b.s", "z", "b.s", true)]
    [InlineData("mini-abu-i", "D a, D b, let D u", "s: a.s > b.s; s: b.s > a.s; z > b.s; u.s > b.s", "a1", "b.s", false)]
    [InlineData("mini-bau-v", "D b, D a, let D u", "s: a.s > b.s; s: b.s > a.s; z > b.s; u.s > b.s", "z", "b.s", true)]
    [InlineData("mini3-cabu-v", "D c, D a, D b, let D u", "s: a.s > b.s; s: b.s > c.s; s: c.s > a.s; z > b.s; u.s > b.s", "z", "b.s", true)]
    public void ThatOtherIsTheVariableTheBoundIsRecordedOn(string form, string locals, string relations, string region, string reader, bool valid)
        => AssertLowerMeets(form, locals, relations, region, reader, valid);

    // SPEC 15.3.6, 8.15.2 (PLAN G2191; RS-6a c3-3): an upper meet of a larger case names an operand that has no candidate there. A request whose least case
    // has an end of its own is not exact then and has no other end, so no judgment asks for that meet as one Origin: the region outlives itself in every
    // case (mr-none-v, mrc-v), and an Origin not proven to outlive it in some case keeps its own record (nomono-u, nomono2-i, mrc-i; nomono2-v is its valid twin).
    // Labels: `artifacts/units/g2199/u1/chain/labels-ring.tsv`, `rawanchor/v13/s2b/p/mr-none-v`, `rs-6a/c3-3/review-1219/labels_g.tsv`.
    [Theory]
    [InlineData("nomono-u", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct I {s}\n    public let v: (ref/i32 during s) -> ref/i32 during s\n    public init(v: (ref/i32 during s) -> ref/i32 during s) => self.v = v@move\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc f<s/T, t/U>(y: ref/i32, z: ref/i32, a1: ref/i32, b1: ref/i32, x0: s/T, x1: t/U) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin z outlives b1\n    var h: Option<C{x}> = .None\n    var m: Option<D{v}> = .None\n    var m2: Option<I{w0}> = .None\n    var q0: Option<D{q}> = .None\n    let r1: Option<ref/(ref/i32 during w0.s) during v.s> = .None\n    let r2: Option<ref/(ref/i32 during w0.s) during z> = .None\n    let g1: Option<s/(ref/i32 during q.s) during w0.s> = .None\n    let r3: Option<ref/(ref/i32 during v.s) during b1> = .None\n    let g2: Option<t/(ref/i32 during v.s) during a1> = .None\n    let r4: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during z) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let d = func [h@move] (w: ref/i32 during z) -> ref/i32 during x.s => w")]
    [InlineData("mr-none-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct E {a, b}\n    public let ca: (ref/i32 during a) -> i32\n    public let cb: (ref/i32 during b) -> i32\n    public init(ca: (ref/i32 during a) -> i32, cb: (ref/i32 during b) -> i32)\n        self.ca = ca@move\n        self.cb = cb@move\nstruct I {s}\n    public let call: (ref/i32 during s) -> i32\n    public let v: ref/i32 during s\n    public init(call: (ref/i32 during s) -> i32, v: ref/i32 during s)\n        self.call = call@move\n        self.v = v\nfunc f<s/T>(y: ref/i32, z: ref/i32, w1: ref/i32, x0: s/T) -> i32\n    s is owner or ref\n    var h: Option<I{x}> = .None\n    var m: Option<E{v}> = .None\n    var mq: Option<C{q}> = .None\n    let g1: Option<ref/(ref/i32 during v.a) during z> = .None\n    let g2: Option<ref/(ref/i32 during v.a) during w1> = .None\n    let g3: Option<ref/(ref/i32 during v.b) during z> = .None\n    let g4: Option<ref/(ref/i32 during v.b) during w1> = .None\n    let bm = m@ref\n    let e1: Option<ref/(ref/i32 during x.s) during bm> = .None\n    let u1: Option<s/(ref/i32 during (v.a and v.b)) during x.s> = .None\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mrc-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct E {a, b}\n    public let ca: (ref/i32 during a) -> i32\n    public let cb: (ref/i32 during b) -> i32\n    public init(ca: (ref/i32 during a) -> i32, cb: (ref/i32 during b) -> i32)\n        self.ca = ca@move\n        self.cb = cb@move\nstruct I {s}\n    public let call: (ref/i32 during s) -> i32\n    public let v: ref/i32 during s\n    public init(call: (ref/i32 during s) -> i32, v: ref/i32 during s)\n        self.call = call@move\n        self.v = v\nfunc f<s/T>(y: ref/i32, z: ref/i32, w1: ref/i32, x0: s/T) -> i32\n    s is owner or ref\n    var h: Option<I{x}> = .None\n    var m: Option<E{v}> = .None\n    var mq: Option<C{q}> = .None\n    let g1: Option<ref/(ref/i32 during v.a) during z> = .None\n    let g2: Option<ref/(ref/i32 during v.a) during w1> = .None\n    let g3: Option<ref/(ref/i32 during v.b) during z> = .None\n    let g4: Option<ref/(ref/i32 during v.b) during w1> = .None\n    let bm = m@ref\n    let e1: Option<ref/(ref/i32 during x.s) during bm> = .None\n    let u1: Option<s/(ref/i32 during (v.a and v.b)) during x.s> = .None\n    let d = func [h@move] (w: ref/i32 during x.s) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "")]
    [InlineData("mrc-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct E {a, b}\n    public let ca: (ref/i32 during a) -> i32\n    public let cb: (ref/i32 during b) -> i32\n    public init(ca: (ref/i32 during a) -> i32, cb: (ref/i32 during b) -> i32)\n        self.ca = ca@move\n        self.cb = cb@move\nstruct I {s}\n    public let call: (ref/i32 during s) -> i32\n    public let v: ref/i32 during s\n    public init(call: (ref/i32 during s) -> i32, v: ref/i32 during s)\n        self.call = call@move\n        self.v = v\nfunc f<s/T>(y: ref/i32, z: ref/i32, w1: ref/i32, x0: s/T) -> i32\n    s is owner or ref\n    var h: Option<I{x}> = .None\n    var m: Option<E{v}> = .None\n    var mq: Option<C{q}> = .None\n    let g1: Option<ref/(ref/i32 during v.a) during z> = .None\n    let g2: Option<ref/(ref/i32 during v.a) during w1> = .None\n    let g3: Option<ref/(ref/i32 during v.b) during z> = .None\n    let g4: Option<ref/(ref/i32 during v.b) during w1> = .None\n    let bm = m@ref\n    let e1: Option<ref/(ref/i32 during x.s) during bm> = .None\n    let u1: Option<s/(ref/i32 during (v.a and v.b)) during x.s> = .None\n    let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let d = func [h@move] (w: ref/i32 during y) -> ref/i32 during x.s => w")]
    [InlineData("nomono2-i", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct I {s}\n    public let v: (ref/i32 during s) -> ref/i32 during s\n    public init(v: (ref/i32 during s) -> ref/i32 during s) => self.v = v@move\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc f<s/T, t/U>(y: ref/i32, z: ref/i32, a1: ref/i32, b1: ref/i32, x0: s/T, x1: t/U) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin z outlives b1\n    origin z outlives a1\n    var h: Option<C{x}> = .None\n    var m: Option<D{v}> = .None\n    var m2: Option<I{w0}> = .None\n    var q0: Option<D{q}> = .None\n    let r1: Option<ref/(ref/i32 during w0.s) during v.s> = .None\n    let r2: Option<ref/(ref/i32 during w0.s) during z> = .None\n    let g1: Option<s/(ref/i32 during q.s) during w0.s> = .None\n    let r3: Option<ref/(ref/i32 during v.s) during b1> = .None\n    let g2: Option<t/(ref/i32 during v.s) during a1> = .None\n    let r4: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during b1) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "UnprovenOriginRelation_Kd: let d = func [h@move] (w: ref/i32 during b1) -> ref/i32 during x.s => w")]
    [InlineData("nomono2-v", "struct C {s}\n    public let call: (ref/i32 during s) -> i32\n    public init(call: (ref/i32 during s) -> i32) => self.call = call@move\nstruct D {s}\n    public let v: ref/i32 during s\n    public init(v: ref/i32 during s) => self.v = v\nstruct I {s}\n    public let v: (ref/i32 during s) -> ref/i32 during s\n    public init(v: (ref/i32 during s) -> ref/i32 during s) => self.v = v@move\nfunc g4(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc f<s/T, t/U>(y: ref/i32, z: ref/i32, a1: ref/i32, b1: ref/i32, x0: s/T, x1: t/U) -> i32\n    s is owner or ref\n    t is owner or ref\n    origin z outlives b1\n    origin z outlives a1\n    var h: Option<C{x}> = .None\n    var m: Option<D{v}> = .None\n    var m2: Option<I{w0}> = .None\n    var q0: Option<D{q}> = .None\n    let r1: Option<ref/(ref/i32 during w0.s) during v.s> = .None\n    let r2: Option<ref/(ref/i32 during w0.s) during z> = .None\n    let g1: Option<s/(ref/i32 during q.s) during w0.s> = .None\n    let r3: Option<ref/(ref/i32 during v.s) during b1> = .None\n    let g2: Option<t/(ref/i32 during v.s) during a1> = .None\n    let r4: Option<ref/(ref/i32 during x.s) during (v.s and y)> = .None\n    let d = func [h@move] (w: ref/i32 during z) -> ref/i32 during x.s => w\n    return 0\npublic func main() => ()\n", "")]
    public void AMeetOfALargerCaseWithAnOperandWithoutACandidateIsNotAskedFor(string form, string program, string record)
        => CompilationTestHelper.AssertRecordsAtLines(form, program, record);

    // `locals`: each local's slot and region (C contravariant, D covariant, V invariant; G the call g4's, without a source), a `var` unless `let`, with no value
    // unless `= a1`; `a > b` is a Type that states `a outlives b`, `s:` in the cases where s is a borrow, `r:` where r is; `origin` a premise; `d` needs `reader` to outlive `region`,
    // and holds the local of the one that is a local's.
    private static void AssertLowerMeets(string form, string locals, string relations, string region, string reader, bool valid)
    {
        var second = relations.Contains("r: ", StringComparison.Ordinal);
        var declared = locals.Split(", ").Select(static x => x.Split(' ')).Select(static x => x[0] == "let" ? (Keyword: x[0], Part: x[1..]) : (Keyword: "var", Part: x))
            .Select(static x => x.Part[0] == "G" ? $"    {x.Keyword} l{x.Part[1]} = g4(.None)\n" : $"    {x.Keyword} l{x.Part[1]}: Option<{x.Part[0]}{{{x.Part[1]}}}> = {(x.Part.Length > 2 ? $".Some(D.init(v: {x.Part[3]}))" : ".None")}\n");
        var premises = relations.Split("; ").Where(static x => !x.Contains(" > ", StringComparison.Ordinal)).Select(static x => $"    {x}\n");
        var stated = relations.Split("; ").Where(static x => x.Contains(" > ", StringComparison.Ordinal))
            .Select(static (x, i) => (Layer: x[1] == ':' ? x[..1] : "ref", Ends: x[(x[1] == ':' ? 3 : 0)..].Split(" > "), Index: i))
            .Select(static x => $"    let e{x.Index}: Option<{x.Layer}/(ref/i32 during {x.Ends[0]}) during {x.Ends[1]}> = .None\n");
        var held = Regex.IsMatch(locals, $@"\b[A-Z] {region.Split('.')[0]}\b") ? region : reader;
        var read = $"let d = func [l{held.Replace(".s", string.Empty)}@move] (w: ref/i32 during {reader}) -> ref/i32 during {region} => w";
        var program = LowerRows[..LowerRows.IndexOf("func f", StringComparison.Ordinal)] + $"func g4(x: Option<ref/i32 during q>) -> ref/i32 during q => $abort(\"no\")\nfunc f<s/T{(second ? ", r/U" : string.Empty)}>(y: ref/i32, z: ref/i32, a1: ref/i32, a2: ref/i32, z2: ref/i32, b1: ref/i32, x0: s/T) -> i32\n    s is owner or ref\n" + (second ? "    r is owner or ref\n" : string.Empty) +
            string.Concat(premises) + string.Concat(declared) + string.Concat(stated) + $"    {read}\n    return 0\n{MainDeclaration}";
        CompilationTestHelper.AssertRecordsAtLines(form, program, valid ? string.Empty : $"UnprovenOriginRelation_Kd: {read}");
    }
}
