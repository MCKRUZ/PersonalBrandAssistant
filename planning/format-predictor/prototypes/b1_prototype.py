"""Prototype of slice 5's B1: hierarchical beta-binomial on a (logit mu, log M) grid.
Measures 90% range coverage, bias, best-format naming and spread-test calibration on planted worlds.

Synthetic data only. Needs numpy and scipy.
  python -I b1_prototype.py 200            coverage, bias and naming (probability rule only), 200 seeds
  python -I b1_prototype.py 60 calibrate   spread-test detection rate per world, 100 bootstrap runs, 60 seeds
"""
import sys
import numpy as np
from scipy.special import betaln, expit, logit
from scipy.stats import beta as beta_dist

NMU, NM, DRAWS, BOOT = 60, 60, 4000, 200
LOGM = np.linspace(0.0, np.log(1e5), NM)


def grid(k, n):
    K, N = k.sum(), n.sum()
    a0, b0 = K + 0.5, N - K + 0.5
    m0 = a0 / (a0 + b0)
    sd = np.sqrt(m0 * (1 - m0) / (N + 2)) / (m0 * (1 - m0))  # sd on logit scale
    lo, hi = logit(m0) - 6 * max(sd, 0.05), logit(m0) + 6 * max(sd, 0.05)
    lmu = np.linspace(lo, hi, NMU)
    mu = expit(lmu)
    MU, LM = np.meshgrid(mu, LOGM, indexing="ij")
    M = np.exp(LM)
    a, b = MU * M, (1 - MU) * M
    ll = (betaln(a[..., None] + k, b[..., None] + n - k) - betaln(a, b)[..., None]).sum(-1)
    lprior = np.log(MU) + np.log(1 - MU) - 1.5 * LM  # BDA p(a,b) ~ (a+b)^-2.5 on (logit mu, log M)
    return a, b, ll, lprior


def posterior_draws(k, n, rng):
    a, b, ll, lprior = grid(k, n)
    lw = ll + lprior
    w = np.exp(lw - lw.max()).ravel()
    w /= w.sum()
    idx = rng.choice(w.size, size=DRAWS, p=w)
    A, B = a.ravel()[idx][:, None], b.ravel()[idx][:, None]
    return rng.beta(A + k, B + n - k)  # DRAWS x G


def lr_stat(k, n):
    a, b, ll, _ = grid(k, n)
    return 2 * (ll.max() - ll[:, -1].max())  # spread vs log M at its upper bound


def spread_p(k, n, rng):
    if k.sum() == 0 or k.sum() == n.sum():
        return 1.0
    obs = lr_stat(k, n)
    p0 = k.sum() / n.sum()
    sims = [lr_stat(rng.binomial(n, p0), n) for _ in range(BOOT)]
    return (1 + sum(s >= obs for s in sims)) / (BOOT + 1)


def run(name, truth_fn, n_per, seeds, do_spread):
    cov, cov_ext, bias, named, detected, rank_ok = [], [], [], 0, 0, []
    for seed in range(seeds):
        rng = np.random.default_rng(seed)
        p = truth_fn(rng)
        n = np.full(p.size, n_per)
        k = rng.binomial(n, p)
        d = posterior_draws(k, n, rng)
        lo, hi = np.quantile(d, 0.05, 0), np.quantile(d, 0.95, 0)
        inside = (p >= lo) & (p <= hi)
        cov.append(inside.mean())
        order = np.argsort(p)
        ext = np.r_[order[:4], order[-4:]]
        cov_ext.append(inside[ext].mean())
        mean = d.mean(0)
        bias.append((mean.mean() - p.mean()) / p.mean())
        rank_ok.append(np.argmax(mean) in order[-3:])
        sp = spread_p(k, n, rng) if do_spread else 0.0
        detected += sp < 0.10
        lead = np.argsort(mean)[-2:]
        p_beats = (d[:, lead[1]] > d[:, lead[0]]).mean()
        named += (sp < 0.10) and (p_beats >= 0.9)
    print(f"{name:28s} cov={np.mean(cov):.3f} ext={np.mean(cov_ext):.3f} "
          f"bias={np.mean(bias):+.3f} lead_in_top3={np.mean(rank_ok):.2f} "
          f"detect={detected/seeds:.2f} named={named/seeds:.2f}", flush=True)


def calibrate_spread(seeds, G=40):
    global BOOT
    BOOT = 100
    worlds = [
        ("null 10% n=50", lambda r: np.full(G, 0.10), 50),
        ("null 10% n=5", lambda r: np.full(G, 0.10), 5),
        ("rare 0.5% n=50", lambda r: np.full(G, 0.005), 50),
        ("beta-drawn n=50", lambda r: r.beta(2, 14, G), 50),
        ("clear winner n=100", lambda r: np.r_[0.35, np.full(G - 1, 0.10)], 100),
    ]
    for name, fn, nper in worlds:
        det = 0
        for s in range(seeds):
            rng = np.random.default_rng(1000 + s)
            p = fn(rng)
            n = np.full(G, nper)
            k = rng.binomial(n, p)
            det += spread_p(k, n, rng) < 0.10
        print(f"{name:20s} detect={det/seeds:.2f}", flush=True)


if __name__ == "__main__":
    seeds = int(sys.argv[1]) if len(sys.argv) > 1 else 200
    if len(sys.argv) > 2 and sys.argv[2] == "calibrate":
        calibrate_spread(seeds)
        sys.exit(0)
    spread = len(sys.argv) > 2 and sys.argv[2] == "spread"
    G = 40
    run("beta-drawn Beta(2,14) n=50", lambda r: r.beta(2, 14, G), 50, seeds, spread)
    run("beta-drawn Beta(2,14) n=5", lambda r: r.beta(2, 14, G), 5, seeds, spread)
    run("even grid 2-30% n=50", lambda r: r.permutation(np.linspace(0.02, 0.30, G)), 50, seeds, spread)
    run("null 10% n=50", lambda r: np.full(G, 0.10), 50, seeds, spread)
    run("null 10% n=5", lambda r: np.full(G, 0.10), 5, seeds, spread)
    run("rare 0.5% n=50", lambda r: np.full(G, 0.005), 50, seeds, spread)
    run("clear winner 35% vs 10% n=100", lambda r: np.r_[0.35, np.full(G - 1, 0.10)], 100, seeds, spread)
