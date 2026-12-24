"""Slice 7 prototype: how many finished channels does Model A need, and what can fool the test?

Synthetic only, no collected data. 40 formats, an overall rate of 10%, channels in enrolment
order: the earlier block trains, the later block is held out.
Data as the plan reads it (revision 3): the Shorts share from 0 to 3 early videos, story types
with a 15% relabelling rate (about 13% wrong, under the hand check's 15%), channels with no early video given their format's training average,
30% of channels with no pace history, uploads seen and age as features with no
effect, no made-for-kids. The intercept is set so the overall rate stays 10% in every world.
B1: beta-binomial per format, posterior mean averaged over a (mu, M) grid with the M^(-3/2)
prior, as slice 5's B1 does. A0: L2 logistic on format alone. A: the same plus the features.
Penalty by 5-fold CV, 2,000 bootstrap resamples. Ships = Q35's rule: A beats B1 and A beats A0, each with the 95% channel
bootstrap range of the mean paired Brier gain above zero.
The revision 1 figures in the plan came from this file's first version (commit a78c924).
Run: python -I -W ignore model_a_prototype.py 100   (100 runs per row, about 20 minutes)
"""
import os
import sys

os.environ.setdefault("OMP_NUM_THREADS", "2")
import numpy as np
from scipy.special import betaln, expit, logit

FORMATS = 40
STORY_TYPES = 7


def make_world(rng, n, base, format_sd, beta, label_error=0.15):
    """Effects act on each channel's true plan; the model sees what the plan allows by day 21."""
    fmt = rng.integers(0, FORMATS, n)
    fmt_eff = rng.normal(0, format_sd, FORMATS)
    short_lean = rng.uniform(0, 1, n)
    pace = rng.normal(0, 1, n)
    no_history = rng.uniform(0, 1, n) < 0.3
    story = rng.integers(0, STORY_TYPES, n)
    story_eff = rng.normal(0, beta["story_sd"], STORY_TYPES)
    rest = (fmt_eff[fmt] + beta["shorts"] * (short_lean - 0.5) * 2
            + beta["pace"] * np.where(no_history, 0.0, pace) + story_eff[story])
    y = rng.uniform(0, 1, n) < expit(centred_intercept(rest, base) + rest)
    early = np.minimum(rng.poisson(1.8, n), 3)
    shorts_seen = rng.binomial(early, short_lean)
    share = np.where(early > 0, shorts_seen / np.maximum(early, 1), np.nan)
    mix = np.zeros((n, STORY_TYPES))
    for i in range(n):
        for _ in range(early[i]):
            seen = story[i] if rng.uniform() > label_error else rng.integers(0, STORY_TYPES)
            mix[i, seen] += 1.0 / early[i]
    mix[early == 0] = np.nan
    pace_seen = np.where(no_history, 0.0, pace)
    uploads_seen = np.log1p(rng.poisson(3, n))
    age = np.log1p(rng.integers(0, 90, n))
    x = np.column_stack([share, pace_seen, no_history.astype(float), uploads_seen, age, mix[:, 1:]])
    return fmt, x, y.astype(float)


def centred_intercept(rest, base):
    """The intercept that keeps the overall rate at base whatever the planted effects."""
    lo, hi = -15.0, 5.0
    for _ in range(60):
        mid = (lo + hi) / 2
        lo, hi = (mid, hi) if expit(mid + rest).mean() < base else (lo, mid)
    return (lo + hi) / 2


def impute(fmt_tr, x_tr, fmt_te, x_te):
    """Format's training average for early content, no flag (plan 3.2)."""
    x_tr, x_te = x_tr.copy(), x_te.copy()
    overall = np.nanmean(x_tr, axis=0)
    for f in range(FORMATS):
        rows = fmt_tr == f
        avg = np.nanmean(x_tr[rows], axis=0) if rows.any() else overall
        avg = np.where(np.isnan(avg), overall, avg)
        for x, sel in ((x_tr, rows), (x_te, fmt_te == f)):
            sub = x[sel]
            sub[np.isnan(sub)] = np.broadcast_to(avg, sub.shape)[np.isnan(sub)]
            x[sel] = sub
    return x_tr, x_te


def b1_predict(fmt_tr, y_tr, fmt_te):
    """Posterior mean averaged over the (mu, M) grid, as the real B1 does."""
    s = np.bincount(fmt_tr, weights=y_tr, minlength=FORMATS)
    n = np.bincount(fmt_tr, minlength=FORMATS).astype(float)
    mus = np.linspace(0.005, 0.6, 80)
    log_ms = np.linspace(np.log(0.5), np.log(5000), 70)
    mu, log_m = np.meshgrid(mus, log_ms, indexing="ij")
    m = np.exp(log_m)
    a, b = (mu * m)[..., None], ((1 - mu) * m)[..., None]
    ll = np.sum(betaln(a + s, b + n - s) - betaln(a, b), axis=-1) - 1.5 * log_m
    w = np.exp(ll - ll.max())
    w /= w.sum()
    post = (a + s) / (a + b + n)
    return np.tensordot(w, post, axes=([0, 1], [0, 1]))[fmt_te]


def design(fmt, x):
    return np.column_stack([np.ones(len(fmt)), np.eye(FORMATS)[fmt], x])


def fit_logistic(d, y, lam):
    w = np.zeros(d.shape[1])
    pen = np.full(d.shape[1], lam)
    pen[0] = 0.0
    for _ in range(30):
        p = expit(d @ w)
        g = d.T @ (p - y) + pen * w
        h = (d * (p * (1 - p))[:, None]).T @ d + np.diag(pen + 1e-9)
        step = np.linalg.solve(h, g)
        w -= step
        if np.max(np.abs(step)) < 1e-7:
            break
    return w


def model_a_predict(fmt_tr, x_tr, y_tr, fmt_te, x_te, rng):
    d_tr, d_te = design(fmt_tr, x_tr), design(fmt_te, x_te)
    folds = rng.permutation(len(y_tr)) % 5
    best_lam, best = None, np.inf
    for lam in (1.0, 4.0, 16.0, 64.0):
        loss = 0.0
        for k in range(5):
            tr, va = folds != k, folds == k
            w = fit_logistic(d_tr[tr], y_tr[tr], lam)
            loss += np.sum((expit(d_tr[va] @ w) - y_tr[va]) ** 2)
        if loss < best:
            best_lam, best = lam, loss
    return expit(d_te @ fit_logistic(d_tr, y_tr, best_lam))


def ships(gain, rng, groups=None, reps=2000):
    if groups is None:
        idx = rng.integers(0, len(gain), (reps, len(gain)))
        return np.quantile(gain[idx].mean(axis=1), 0.025) > 0
    ids = np.unique(groups)
    by = [gain[groups == g] for g in ids]
    sums = np.array([v.sum() for v in by]); counts = np.array([len(v) for v in by])
    pick = rng.integers(0, len(ids), (reps, len(ids)))
    means = sums[pick].sum(axis=1) / counts[pick].sum(axis=1)
    return np.quantile(means, 0.025) > 0


def run(world, n, sims, seed, test_share=0.4):
    rng = np.random.default_rng(seed)
    out = {"chan": 0, "fmt": 0}
    for _ in range(sims):
        fmt, x, y = make_world(rng, n, *world)
        cut = int(n * (1 - test_share))
        x_tr, x_te = impute(fmt[:cut], x[:cut], fmt[cut:], x[cut:])
        yt, ft = y[cut:], fmt[cut:]
        p_b1 = b1_predict(fmt[:cut], y[:cut], ft)
        p_a = model_a_predict(fmt[:cut], x_tr, y[:cut], ft, x_te, rng)
        e = np.zeros((n, 0))
        p_a0 = model_a_predict(fmt[:cut], e[:cut], y[:cut], ft, e[cut:], rng)
        g1 = (p_b1 - yt) ** 2 - (p_a - yt) ** 2
        g2 = (p_a0 - yt) ** 2 - (p_a - yt) ** 2
        out["chan"] += ships(g1, rng) and ships(g2, rng)
        out["fmt"] += ships(g1, rng, ft) and ships(g2, rng, ft)
    return {k: v / sims for k, v in out.items()}


ZERO = {"shorts": 0.0, "pace": 0.0, "story_sd": 0.0}
MODERATE = {"shorts": 0.8, "pace": 0.5, "story_sd": 0.5}
STRONG = {"shorts": 1.2, "pace": 0.8, "story_sd": 0.8}
WORLDS = {
    "no effect": (0.10, 0.0, ZERO),
    "format only": (0.10, 0.6, ZERO),
    "features, moderate": (0.10, 0.6, MODERATE),
    "features, strong": (0.10, 0.6, STRONG),
}

N_LIST = (200, 500, 1000, 2000)
SPLITS = ((600, 400), (600, 800), (600, 1000), (600, 1400))
if __name__ == "__main__":
    sims = int(sys.argv[1]) if len(sys.argv) > 1 else 100
    print(f"{'world':20s} {'train':>5s} {'test':>5s}  ships")
    for name, world in WORLDS.items():
        for tr, te in SPLITS:
            r = run(world, tr + te, sims, seed=13 + 7 * tr + te, test_share=te / (tr + te))
            print(f"{name:20s} {tr:5d} {te:5d}  {r['chan']:.2f}", flush=True)
