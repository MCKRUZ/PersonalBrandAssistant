"""Prototype of slice 5's B1: hierarchical beta-binomial on a (logit mu, log M) grid.
Measures 90% range coverage, bias, best-format naming and spread-test calibration on planted worlds.

Synthetic data only. Needs numpy and scipy. Every mode prints one line per world.
  python -I b1_prototype.py 200 [exp]            coverage, bias, naming by the probability rule alone, 200 seeds
  python -I b1_prototype.py 60 calibrate [exp]   spread test and full naming rule, 100 bootstrap runs, 60 seeds
exp is the starting belief's exponent on M (default -1.5; -0.5 is Gelman et al.'s (a+b)^-2.5).
"""
import sys
import numpy as np
from scipy.special import betaln, expit, logit

NMU, NM, DRAWS, BOOT = 60, 60, 4000, 100
LOGM = np.linspace(0.0, np.log(1e5), NM)
EXP_M = -1.5
G = 40


EDGE_LIMIT = 1e-3


def make_grid(k, n, widen=1.0):
    """The grid is centred on the observed data's B0 and reused for every bootstrap replicate."""
    K, N = k.sum(), n.sum()
    a0, b0 = K + 0.5, N - K + 0.5
    m0 = a0 / (a0 + b0)
    sd = np.sqrt(m0 * (1 - m0) / (N + 2)) / (m0 * (1 - m0))  # sd on logit scale
    half = 6 * max(sd, 0.05) * widen
    lmu = np.linspace(logit(m0) - half, logit(m0) + half, NMU)
    MU, LM = np.meshgrid(expit(lmu), LOGM, indexing="ij")
    M = np.exp(LM)
    a, b = MU * M, (1 - MU) * M
    lprior = np.log(MU) + np.log(1 - MU) + EXP_M * LM
    return a, b, lprior


def loglik(a, b, k, n):
    return (betaln(a[..., None] + k, b[..., None] + n - k) - betaln(a, b)[..., None]).sum(-1)


def weights(k, n):
    """Doubles the mu range until the two outermost rows at each end hold under EDGE_LIMIT of the weight."""
    for widen in (1.0, 2.0, 4.0, 8.0):
        a, b, lprior = make_grid(k, n, widen)
        lw = loglik(a, b, k, n) + lprior
        w = np.exp(lw - lw.max())
        w /= w.sum()
        edge = w[:2].sum() + w[-2:].sum()
        if edge < EDGE_LIMIT:
            break
    return a, b, w, edge


def posterior(k, n, rng):
    a, b, w, edge = weights(k, n)
    idx = rng.choice(w.size, size=DRAWS, p=w.ravel())
    A, B = a.ravel()[idx][:, None], b.ravel()[idx][:, None]
    return rng.beta(A + k, B + n - k), edge, (a, b)


def lr_stat(a, b, k, n):
    ll = loglik(a, b, k, n)
    return 2 * (ll.max() - ll[:, -1].max())  # best point against formats sharing one rate (log M at its top)


def spread_p(k, n, grid, rng):
    if k.sum() == 0 or k.sum() == n.sum():
        return 1.0
    a, b = grid
    obs = lr_stat(a, b, k, n)
    p0 = k.sum() / n.sum()
    sims = [lr_stat(a, b, rng.binomial(n, p0), n) for _ in range(BOOT)]
    return (1 + sum(s >= obs for s in sims)) / (BOOT + 1)


def leader_beats_all(d):
    mean = d.mean(0)
    lead = int(np.argmax(mean))
    others = [g for g in range(d.shape[1]) if g != lead]
    return min((d[:, lead] > d[:, g]).mean() for g in others)


def world_n(rng, n_per):
    return rng.integers(5, 51, G) if n_per == "uneven" else np.full(G, n_per)


def run(name, truth_fn, n_per, seeds, do_spread, seed0=0):
    cov, cov_ext, bias, edges, rank_ok = [], [], [], [], []
    named = detected = 0
    for seed in range(seed0, seed0 + seeds):
        rng = np.random.default_rng(seed)
        p = truth_fn(rng)
        n = world_n(rng, n_per)
        k = rng.binomial(n, p)
        d, edge, grid = posterior(k, n, rng)
        edges.append(edge)
        lo, hi = np.quantile(d, 0.05, 0), np.quantile(d, 0.95, 0)
        inside = (p >= lo) & (p <= hi)
        cov.append(inside.mean())
        order = np.argsort(p)
        cov_ext.append(inside[np.r_[order[:4], order[-4:]]].mean())
        mean = d.mean(0)
        bias.append((mean.mean() - p.mean()) / p.mean())
        rank_ok.append(np.argmax(mean) in order[-3:])
        sp = spread_p(k, n, grid, rng) if do_spread else 0.0
        detected += sp < 0.10
        named += (sp < 0.10) and (leader_beats_all(d) >= 0.9)
    print(f"{name:34s} cov={np.mean(cov):.3f} ext={np.mean(cov_ext):.3f} overall_bias={np.mean(bias):+.3f} "
          f"lead_in_top3={np.mean(rank_ok):.2f} detect={detected/seeds:.2f} named={named/seeds:.2f} "
          f"max_edge_weight={np.max(edges):.1e}", flush=True)


WORLDS = [
    ("beta-drawn Beta(2,14) n=50", lambda r: r.beta(2, 14, G), 50),
    ("beta-drawn Beta(2,14) n=5", lambda r: r.beta(2, 14, G), 5),
    ("beta-drawn Beta(2,14) n=5..50", lambda r: r.beta(2, 14, G), "uneven"),
    ("even grid 2-30% n=50", lambda r: r.permutation(np.linspace(0.02, 0.30, G)), 50),
    ("null 10% n=50", lambda r: np.full(G, 0.10), 50),
    ("null 10% n=5", lambda r: np.full(G, 0.10), 5),
    ("null 10% n=5..50", lambda r: np.full(G, 0.10), "uneven"),
    ("rare 0.5% n=50", lambda r: np.full(G, 0.005), 50),
    ("clear winner 35% vs 10% n=100", lambda r: np.r_[0.35, np.full(G - 1, 0.10)], 100),
]

if __name__ == "__main__":
    seeds = int(sys.argv[1]) if len(sys.argv) > 1 else 200
    calibrate = len(sys.argv) > 2 and sys.argv[2] == "calibrate"
    rest = sys.argv[3:] if calibrate else sys.argv[2:]
    if rest:
        EXP_M = float(rest[0])
    for name, fn, nper in WORLDS:
        if calibrate and name.startswith("even grid"):
            continue
        run(name, fn, nper, seeds, calibrate)
