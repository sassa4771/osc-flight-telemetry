"""
send_position_test.py
既知の位置を 1 点ずつ止めて送り、cluster 側の位置の反映を確認するテスト。

各点で同じ値を送り続けるので、モニターの POSITION / TRACK の値と機体の場所を
ここに表示される「期待するワールド位置」と見比べられます。
姿勢は常に roll = pitch = yaw = 0 (機首 +Z) です。

使い方
    python send_position_test.py                       # この PC の cluster へ
    python send_position_test.py --ip 192.168.0.10 --hold 8
    python send_position_test.py --point 0 0 10 --hold 20   # 1 点だけ
"""

import argparse
import time

from pythonosc import udp_client

HOME = (0.0, 0.0, 0.0)   # シーンに置いた PlaneBody の位置 (POS_SCALE = 1.0 のとき)
POINTS = [
    ("初期位置", (0.0, 0.0, 0.0)),
    ("前へ 10 m", (0.0, 0.0, 10.0)),
    ("右へ 3 m", (3.0, 0.0, 0.0)),
    ("上へ 2 m", (0.0, 2.0, 0.0)),
    ("左 3 m・上 1 m・前 5 m", (-3.0, 1.0, 5.0)),
    ("初期位置", (0.0, 0.0, 0.0)),
]


def main():
    parser = argparse.ArgumentParser(description="Send known positions to /plane/pos.")
    parser.add_argument("--ip", default="127.0.0.1")
    parser.add_argument("--port", type=int, default=9000)
    parser.add_argument("--hz", type=float, default=20.0)
    parser.add_argument("--hold", type=float, default=5.0, help="1 点で止まる秒数")
    parser.add_argument("--point", type=float, nargs=3, metavar=("X", "Y", "Z"), help="この 1 点だけを送る")
    args = parser.parse_args()

    points = [("指定した点", tuple(args.point))] if args.point else POINTS
    client = udp_client.SimpleUDPClient(args.ip, args.port)
    print(f"送信先 {args.ip}:{args.port}", flush=True)
    for name, pos in points:
        world = tuple(h + p for h, p in zip(HOME, pos))
        print(f"{time.strftime('%H:%M:%S')}  {name}: 送信 {pos}  -> 期待するワールド位置 "
              f"({world[0]:.2f}, {world[1]:.2f}, {world[2]:.2f})", flush=True)
        for _ in range(max(1, round(args.hold * args.hz))):
            client.send_message("/plane/data", [0.0, 0.0, 0.0, 90.0, 90.0])
            client.send_message("/plane/pos", [float(v) for v in pos])
            time.sleep(1.0 / args.hz)
    print("送信完了", flush=True)


if __name__ == "__main__":
    main()
