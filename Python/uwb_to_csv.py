"""
uwb_to_csv.py
TAB5 の記録 (UWB の距離 + 機体の姿勢) を、send_osc.py で送れる CSV に変換する。

    python uwb_to_csv.py 20261224_095625_tab5.csv -o uwb_20261224_095625.csv

使う行
    $POS ... アンカー 4 台との距離 d0..d3 (m)。機器が計算した x, y は、アンカーが 4 m 四方に
             ある設定のままの値で実際の位置ではないので使わない。
    DAT (20 列) ... 姿勢 roll, pitch, yaw とサーボ s0, s2
    DAT (4 列、力覚センサー) は無視する。

位置の求め方
    水平: アンカーの配置と軌跡を、距離だけから同時に推定する (アンカーは A0-A1-A2-A3 の順に
          一周する四角形、A0-A3 が発射側)。原点は発射前の位置、+Z は A0 -> A1 の向き。
    高さ: アンカーの高さがほぼ同じなので UWB からは求まらない。次の推定値を使う。
          発射から最初の接地まで = 加速度と姿勢の積分 (発射で 0、接地で床になるように初速を決める)
          接地した後 = 床、拾われた後 = 発射の高さ (0) と仮定

numpy と scipy が必要。
"""

import argparse
import csv

import numpy as np
from scipy.interpolate import BSpline
from scipy.optimize import least_squares

G = 9.80665
FPS = 50                 # send_osc.py の FPS と同じ
FLOOR_Y = -0.7           # 発射点から見た床の高さ (m)
RANGE_SIGMA = 0.15       # 距離の誤差の目安 (m)
ACC_SIGMA = 6.0          # 軌跡の加速度の目安 (m/s^2)
GYM = (43.0, 31.0)       # 推定の初期値にするアンカーの間隔 (m)


def load(path):
    pos, imu, launch = [], [], None
    with open(path, encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            w = row["raw"].split(",")
            if w[0] == "$POS" and len(w) == 11:
                pos.append([float(v) for v in w[1:]])
            elif w[0] == "DAT" and len(w) == 20:
                imu.append([float(v) for v in w[2:]])
            elif "Launch Detected" in row["raw"] and launch is None and imu:
                launch = imu[-1][0]
    if launch is None:
        raise SystemExit("'Launch Detected!' の行がありません")
    pos, imu = np.array(pos), np.array(imu)
    return (pos[:, 0] - launch) / 1000, pos[:, 5:9], (imu[:, 0] - launch) / 1000, imu


def solve_horizontal(t, dist):
    """距離だけから、アンカー 4 台の配置と水平の軌跡を推定する。"""
    fresh = dist > 0
    fresh[1:] &= np.abs(np.diff(dist, axis=0)) > 1e-6     # 前回と同じ値は更新されていない古い値
    i, j = np.where(fresh)
    d, tt = dist[i, j], t[i]
    t0, t1 = t[0], t[-1]
    # t = 0 に節点を 3 つ重ね、発射の瞬間に速度が不連続に変わることを許す
    inner = np.r_[np.arange(-4, 0, 2.0), 0, 0, np.arange(0, 5, 0.5), np.arange(5, t1 - 0.5, 1.0)]
    knots = np.r_[[t0] * 4, inner[(inner > t0 + 0.3)], [t1 + 1e-6] * 4]
    n = len(knots) - 4
    basis = BSpline(knots, np.eye(n), 3)
    B = basis(tt)
    grid = np.arange(t0, t1, 0.25)
    B2 = basis(grid, 2) * np.sqrt(0.25)
    still = basis(np.arange(t0, -0.1, 0.25), 1) / 0.05   # 発射前は静止

    def split(p):
        a = np.array([[0, 0], [p[0], 0], [p[1], p[2]], [p[3], p[4]]])
        return a, p[5:].reshape(n, 2)

    def error(p):
        a, c = split(p)
        return np.linalg.norm(B @ c - a[j], axis=1) - d

    def residual(p):
        c = split(p)[1]
        # 角の直角とのずれを 1 m 程度に抑える
        shape = [p[1] - p[0], p[3], p[4] - p[2]]
        return np.r_[error(p) / RANGE_SIGMA, (B2 @ c).ravel() / ACC_SIGMA, (still @ c).ravel(), shape]

    L, W = GYM
    g = np.array([knots[k + 1:k + 4].mean() for k in range(n)])
    start = np.c_[np.interp(g, [0, 4, 8, 40], [4, L * .7, L * .7, 5]), np.full(n, W / 2)]
    fit = least_squares(residual, np.r_[L, L, W, 0, W, start.ravel()], loss="soft_l1", max_nfev=150)
    anchors, c = split(fit.x)
    return anchors, BSpline(knots, c, 3), np.abs(error(fit.x)), (t0, t1)


def solve_height(ti, imu):
    """最初の接地までの高さ (発射点からの相対)。返り値は (時刻, 高さ)。"""
    acc, roll, pitch = imu[:, 2:5], np.radians(imu[:, 8]), np.radians(imu[:, 9])
    up = (acc[:, 0] * np.sin(pitch) + acc[:, 1] * np.cos(pitch) * np.sin(roll)
          + acc[:, 2] * np.cos(pitch) * np.cos(roll) - 1.0) * G
    shock = np.linalg.norm(acc, axis=1) > 2.0
    hit = ti[np.argmax((ti > 0.5) & shock)]               # 発射の衝撃より後の最初の衝撃
    k = (ti > 0.15) & (ti < hit)                          # 発射直後は加速度計が飽和するので除く
    t = np.r_[0.0, ti[k], hit]
    a = np.r_[up[k][0], up[k], up[k][-1]]
    v = np.r_[0, np.cumsum((a[1:] + a[:-1]) / 2 * np.diff(t))]
    h = np.r_[0, np.cumsum((v[1:] + v[:-1]) / 2 * np.diff(t))]
    return t, h + (FLOOR_Y - h[-1]) * t / hit


def main():
    ap = argparse.ArgumentParser(description="TAB5 の UWB 記録を send_osc.py 用の CSV に変換する")
    ap.add_argument("log")
    ap.add_argument("-o", "--output", default="uwb_flight.csv")
    ap.add_argument("--mirror", action="store_true", help="左右を反転する (アンカーが逆回りのとき)")
    args = ap.parse_args()

    t, dist, ti, imu = load(args.log)
    anchors, track, err, (t0, t1) = solve_horizontal(t, dist)
    th, h = solve_height(ti, imu)

    # 止まった後、最初に大きく動き出した時刻を「拾われた」とする
    gyro = np.linalg.norm(imu[:, 5:8], axis=1)
    rate = np.array([np.median(gyro[(ti >= x) & (ti < x + 0.5)]) for x in np.arange(5, t1 - 1, 0.25)])
    pick = np.arange(5, t1 - 1, 0.25)[np.argmax(rate > 25)] if (rate > 25).any() else t1 + 1

    ts = np.arange(np.ceil(max(t0, ti[0]) * FPS), np.floor(min(t1, ti[-1]) * FPS) + 1) / FPS
    p = track(ts) - track(-0.1)
    x = -p[:, 1] * (-1 if args.mirror else 1)             # 右が正
    y = np.interp(ts, np.r_[th, pick, pick + 1.0], np.r_[h, FLOOR_Y, 0.0])

    rest = (ti > -3) & (ti < -0.2)
    ang = np.degrees(np.unwrap(np.radians(imu[:, [8, 10]]), axis=0))
    roll = (np.interp(ts, ti, ang[:, 0]) + 180) % 360 - 180
    yaw = -(np.interp(ts, ti, ang[:, 1]) - ang[rest, 1].mean())   # 記録は左が正、送る値は右が正
    yaw = (yaw + 180) % 360 - 180
    pitch = np.interp(ts, ti, imu[:, 9])
    # 記録は「右の翼が下がる = 正」「機首上げ = 正」、送る値は逆
    cols = [ts, -roll, -pitch, yaw, np.interp(ts, ti, imu[:, 11]), np.interp(ts, ti, imu[:, 13]), x, y, p[:, 0]]
    with open(args.output, "w", encoding="utf-8", newline="") as f:
        w = csv.writer(f)
        w.writerow(["t_s", "roll", "pitch", "yaw", "sv1", "sv3", "pos_x", "pos_y", "pos_z"])
        w.writerows([[round(float(v), 3) for v in r] for r in zip(*cols)])

    print("アンカーの推定配置 (m):", anchors.round(2).tolist())
    print(f"距離の残差: 中央値 {np.median(err):.3f} m, 90% {np.percentile(err, 90):.2f} m")
    print(f"最初の接地 {th[-1]:.2f} s, 最高点 {h.max():.2f} m, 拾われた時刻 {pick:.2f} s")
    print(f"{args.output}: {len(ts)} 行 ({ts[0]:.2f} .. {ts[-1]:.2f} s)")


if __name__ == "__main__":
    main()
