"""Slice 7 prototype: how many finished channels does Model A need, and what can fool the test?

Synthetic only, no collected data. 40 formats, an overall rate of 10%, channels in enrolment
order, the first 60% train and the last 40% are held out.
B1: beta-binomial per format, posterior mean averaged over a (mu, M) grid with the M^(-3/2)
prior, as slice 5's B1 does.
A0: L2 logistic on format alone. A: the same plus channel features. Penalty by 5-fold CV.
A comparison "wins" when the mean paired Brier gain on the held-out block has a 95% channel
bootstrap range above zero. "both" is the plan's ship rule (Q35): A beats B1 and A beats A0.
Run: python -I model_a_prototype.py 100   (100 runs per row, about 6 minutes)
"""
import os
import sys

os.environ.setdefault("OMP_NUM_THREADS", "2")
import numpy as np
from scipy.special import betaln, expit, logit

FORMATS = 40
STORY_TYPES = 7


def make_world(rng, n, base, format_sd, beta):
    fmt = rng.integers(0, FORMATS, n)
    fmt_eff = rng.normal(0, format_sd, FORMATS)
    shorts = rng.uniform(0, 1, n)
    pace = rng.normal(0, 1, n)
    story = rng.integers(0, STORY_TYPES, n)
    story_eff = rng.normal(0, beta["story_sd"], STORY_TYPES)
    kids = rng.uniform(0, 1, n) < 0.1
    eta = (logit(base) + fmt_eff[fmt] + beta["shorts"] * (shorts - 0.5) * 2
           + beta["pace"] * pace + story_eff[story] + beta["kids"] * kids)
    y = rng.uniform(0, 1, n) < expit(eta)
    x = np.column_stack([(shorts - 0.5) * 2, pace, kids.astype(float),
                         np.eye(STORY_TYPES)[story][:, 1:]])
    return fmt, x, y.astype(float)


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


def ships(gain, rng, reps=1000):
    idx = rng.integers(0, len(gain), (reps, len(gain)))
    return np.quantile(gain[idx].mean(axis=1), 0.025) > 0


def run(world, n, sims, seed, test_share=0.4):
    rng = np.random.default_rng(seed)
    out = {"a>b1": 0, "a0>b1": 0, "a>a0": 0, "both": 0}
    for _ in range(sims):
        fmt, x, y = make_world(rng, n, *world)
        cut = int(n * (1 - test_share))
        yt = y[cut:]
        p_b1 = b1_predict(fmt[:cut], y[:cut], fmt[cut:])
        p_a = model_a_predict(fmt[:cut], x[:cut], y[:cut], fmt[cut:], x[cut:], rng)
        e = np.zeros((n, 0))
        p_a0 = model_a_predict(fmt[:cut], e[:cut], y[:cut], fmt[cut:], e[cut:], rng)
        g1 = (p_b1 - yt) ** 2 - (p_a - yt) ** 2
        g0 = (p_b1 - yt) ** 2 - (p_a0 - yt) ** 2
        g2 = (p_a0 - yt) ** 2 - (p_a - yt) ** 2
        s1, s0, s2 = ships(g1, rng), ships(g0, rng), ships(g2, rng)
        out["a>b1"] += s1; out["a0>b1"] += s0; out["a>a0"] += s2; out["both"] += s1 and s2
    return {k: v / sims for k, v in out.items()}


ZERO = {"shorts": 0.0, "pace": 0.0, "story_sd": 0.0, "kids": 0.0}
MODERATE = {"shorts": 0.8, "pace": 0.5, "story_sd": 0.5, "kids": -0.5}
STRONG = {"shorts": 1.2, "pace": 0.8, "story_sd": 0.8, "kids": -0.8}
WORLDS = {
    "no effect": (0.10, 0.0, ZERO),
    "format only": (0.10, 0.6, ZERO),
    "features, moderate": (0.10, 0.6, MODERATE),
    "features, strong": (0.10, 0.6, STRONG),
}

N_LIST = (200, 500, 1000, 2000)
if __name__ == "__main__":
    sims = int(sys.argv[1]) if len(sys.argv) > 1 else 100
    print(f"{'world':20s} {'resolved':>8s}  A>B1  A0>B1  A>A0  both")
    for name, world in WORLDS.items():
        for n in N_LIST:
            r = run(world, n, sims, seed=7 + n)
            print(f"{name:20s} {n:8d}  {r['a>b1']:.2f}  {r['a0>b1']:.2f}   {r['a>a0']:.2f}  {r['both']:.2f}", flush=True)
