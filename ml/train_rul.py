"""Remaining-useful-life model on the public NASA C-MAPSS FD001 engine data.

Shows the predictive-maintenance method with a measured error and a baseline.
It is a separate experiment: the app does not use this model, and it says
nothing about sewing machines until it is trained on their own history.

    python ml/train_rul.py CMAPSSData.zip            # prints the results
    python ml/train_rul.py CMAPSSData.zip --write    # also rewrites ml/RESULTS.md

Data: https://data.nasa.gov/docs/legacy/CMAPSSData.zip (NASA, public). It is not kept in this repository.
"""
import argparse
import io
import zipfile
from pathlib import Path

import numpy as np
import pandas as pd
from sklearn.ensemble import HistGradientBoostingRegressor
from sklearn.linear_model import Ridge
from sklearn.model_selection import GroupKFold
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler

SEED = 2026
CAP = 125  # usual for this data: early in its life an engine shows no wear, so RUL above 125 cycles isn't told apart
WINDOW = 20
COLUMNS = ["engine", "cycle", "set1", "set2", "set3"] + [f"s{i}" for i in range(1, 22)]


def load(path):
    with zipfile.ZipFile(path) as z:
        def table(name, **kw):
            return pd.read_csv(io.BytesIO(z.read(name)), sep=r"\s+", header=None, **kw)
        train, test = table("train_FD001.txt", names=COLUMNS), table("test_FD001.txt", names=COLUMNS)
        truth = table("RUL_FD001.txt")[0].to_numpy()
    train["rul"] = train.groupby("engine")["cycle"].transform("max") - train["cycle"]
    return train, test, truth


def features(df, sensors):
    """Only past and present readings of the same engine: value, rolling mean and spread, change over the window."""
    g = df.groupby("engine")[sensors]
    roll = g.rolling(WINDOW, min_periods=1)
    mean = roll.mean().reset_index(level=0, drop=True)
    std = roll.std().reset_index(level=0, drop=True).fillna(0)
    first = g.transform("first")
    return pd.concat([df["cycle"], df[sensors], mean.add_suffix("_mean"), std.add_suffix("_std"), (mean - first).add_suffix("_drift")], axis=1)


def models():
    return {
        "Ridge regression": make_pipeline(StandardScaler(), Ridge(alpha=10.0)),
        "Gradient boosting": HistGradientBoostingRegressor(max_iter=250, learning_rate=0.05, max_leaf_nodes=15, min_samples_leaf=40,
                                                           l2_regularization=1.0, early_stopping=False, random_state=SEED),
    }


def errors(truth, predicted):
    d = predicted - truth
    return float(np.sqrt(np.mean(d ** 2))), float(np.mean(np.abs(d)))


def age_baseline(train):
    """What maintenance by average life does: average engine life minus the cycles already run."""
    life = train.groupby("engine")["cycle"].max().mean()
    return lambda df: np.clip(life - df["cycle"].to_numpy(), 0, CAP)


def run(path):
    train, test, truth = load(path)
    sensors = [c for c in COLUMNS[5:] if train[c].std() > 1e-3]  # chosen on training data only
    x, y = features(train, sensors), train["rul"].clip(upper=CAP).to_numpy()

    names = ["Average of the training data", "Average life minus age"] + list(models())
    cv = {n: [] for n in names}
    for fit, held in GroupKFold(n_splits=5).split(x, y, groups=train["engine"]):
        assert not set(train["engine"].iloc[fit]) & set(train["engine"].iloc[held])
        cv[names[0]].append(errors(y[held], np.full(len(held), y[fit].mean())))
        cv[names[1]].append(errors(y[held], age_baseline(train.iloc[fit])(train.iloc[held])))
        for n, m in models().items():
            cv[n].append(errors(y[held], np.clip(m.fit(x.iloc[fit], y[fit]).predict(x.iloc[held]), 0, CAP)))

    # NASA's own test engines: one prediction per engine, at its last recorded cycle.
    last = test.groupby("engine")["cycle"].idxmax()
    xt, yt = features(test, sensors).loc[last], np.minimum(truth, CAP)
    final = {names[0]: np.full(len(yt), y.mean()), names[1]: age_baseline(train)(test.loc[last])}
    for n, m in models().items():
        final[n] = np.clip(m.fit(x, y).predict(xt), 0, CAP)
    return {
        "engines": train["engine"].nunique(), "rows": len(train), "test": len(yt), "sensors": len(sensors),
        "cv": {n: np.mean(v, axis=0) for n, v in cv.items()},
        "final": {n: errors(yt, p) for n, p in final.items()},
        "uncapped": {n: errors(truth, p) for n, p in final.items()},
        "near": (int((yt <= 30).sum()), {n: errors(yt[yt <= 30], p[yt <= 30]) for n, p in final.items()}),
    }


def report(r):
    n_near, near = r["near"]
    base, best = r["final"]["Average life minus age"], r["final"]["Gradient boosting"]
    lines = [
        "# Predicting remaining life: NASA C-MAPSS FD001",
        "",
        "How many cycles an engine has left before it fails, predicted from its sensor readings.",
        "**The data is NASA's simulated jet-engine data, not sewing machines.** The app does not use this model; a factory needs its own machine history to train one.",
        "",
        f"On NASA's {r['test']} test engines, gradient boosting is off by {best[1]:.1f} cycles on average (RMSE {best[0]:.1f}). "
        f"Maintenance by average life is off by {base[1]:.1f} (RMSE {base[0]:.1f}).",
        "",
        "| Model | Test RMSE | Test MAE | Cross-validation RMSE | Cross-validation MAE | Test MAE, "
        f"{n_near} engines with 30 cycles or fewer left |",
        "|---|---|---|---|---|---|",
    ]
    for n in r["final"]:
        t, c = r["final"][n], r["cv"][n]
        lines.append(f"| {n} | {t[0]:.1f} | {t[1]:.1f} | {c[0]:.1f} | {c[1]:.1f} | {near[n][1]:.1f} |")
    lines += [
        "",
        "All errors are in cycles; lower is better.",
        "",
        "## Method",
        "",
        f"- Training: {r['engines']} engines run to failure, {r['rows']:,} rows, {r['sensors']} sensors that vary.",
        f"- Features: the reading, its mean and spread over the last {WINDOW} cycles, its drift from the first reading, and the engine's age. Nothing from later cycles.",
        "- Cross-validation is 5-fold by engine: no engine is in both the training and the held-out part.",
        "- The test figures are for one prediction per engine at its last recorded cycle, with NASA's true values. Settings were not tuned on the test engines.",
        f"- Remaining life is capped at {CAP} cycles, as is common for this data. Against the uncapped true values the gradient-boosting RMSE is {r['uncapped']['Gradient boosting'][0]:.1f}.",
        "",
        "Data: [CMAPSS Jet Engine Simulated Data](https://data.nasa.gov/dataset/cmapss-jet-engine-simulated-data), NASA.",
        "",
    ]
    return "\n".join(lines)


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("zip")
    p.add_argument("--write", action="store_true")
    a = p.parse_args()
    text = report(run(a.zip))
    if a.write:
        Path(__file__).with_name("RESULTS.md").write_text(text, encoding="utf-8")
    print(text)
