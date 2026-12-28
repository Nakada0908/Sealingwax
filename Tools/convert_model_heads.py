"""278 の納品データを変換する。依存パッケージは numpy、scipy、Pillow。

python3 -B Tools/convert_model_heads.py /tmp/model-head-previews
"""

import argparse
import json
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage


DELIVERIES = Path.home() / "workspace/dot-packages/pkg60-model-mass-production/deliveries"
OUTPUT = Path(__file__).resolve().parents[1] / "Assets/WaxFluidPrototype/Resources/HeadPatterns"
SIZE = 1024
PIXELS_PER_MM = SIZE / 25
MAX_DEPTH_MM = 0.60


def bake(directory):
    parts = json.loads((directory / "parts.json").read_text(encoding="utf-8"))
    with Image.open(directory / "pattern_parts.png") as image:
        if image.size != (SIZE, SIZE) or image.mode != "RGB":
            raise ValueError(f"{directory}: 1024×1024 RGB の部品図が必要です")
        # 部品図は押印面の正面図。ゲーム側の座標は押した跡の向き。
        labels = np.asarray(image)[:, ::-1]

    # 納品図は重なりを合成済み。色は最前面の部品を識別するために使う。
    heights = np.zeros((SIZE, SIZE))
    covered = np.zeros_like(heights, dtype=bool)
    for part in sorted(parts, key=lambda p: p["overlap_order"]):
        color = tuple(bytes.fromhex(part["color"].removeprefix("#")))
        mask = np.all(labels == color, axis=2)
        depth = part["depth_mm"]
        if not mask.any() or np.any(covered & mask) or not 0 <= depth <= MAX_DEPTH_MM:
            raise ValueError(f"{directory}: 部品の色または深さが不正です {part['name']}")
        covered |= mask
        if depth == 0:
            continue

        # 深さ仕様 v1。部品の最大内接円の直径で斜面幅を選ぶ。
        distance = ndimage.distance_transform_edt(mask) / PIXELS_PER_MM
        diameter = 2 * distance.max()
        if diameter >= 3.2:
            slope = 1.7
        elif diameter >= 1.6:
            slope = 0.9
        else:
            slope = 0.8
        t = np.minimum(distance[mask] / slope, 1)
        dome = 0.5 - 0.5 * np.cos(np.pi * t)
        heights[mask] = depth * (0.30 + 0.70 * dome)

    if not covered.all():
        raise ValueError(f"{directory}: 部品定義にない色があります")
    raised = heights > 0
    smoothed = ndimage.gaussian_filter(heights, sigma=1.2)
    smoothed[~raised] = 0
    # 柄ごとに正規化し、納品時の最大深さを共通の 0.60mm スケールに戻す。
    normalized = smoothed / smoothed.max()
    peak_mm = max(part["depth_mm"] for part in parts)
    print(f"{directory.name} 平均相対深さ {normalized[raised].mean():.3f} 最大 {peak_mm:.2f} mm")
    return normalized * peak_mm / MAX_DEPTH_MM


def save_previews(depth, directory, name):
    height = np.rint(depth * 255).astype(np.uint8)
    Image.fromarray(height).save(directory / f"{name}-height.png")
    # trial-bee-v2 と同じ照明で赤ワックスの陰影を確認する。
    dy, dx = np.gradient(-depth)
    normals = np.stack((-3.6 * dx, -3.6 * dy, np.ones_like(depth)), axis=-1)
    normals /= np.linalg.norm(normals, axis=-1, keepdims=True)
    light = np.clip(normals @ [-0.45, -0.55, 0.71], 0, 1)
    shade = 0.30 + 1.05 * light - 0.35 * depth
    rgb = shade[..., None] * [0.66, 0.13, 0.15] + 0.35 * light[..., None] ** 18
    Image.fromarray((np.clip(rgb, 0, 1) * 255).astype(np.uint8)).save(directory / f"{name}-wax.png")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("previews", type=Path, help="確認用画像の出力先")
    previews = parser.parse_args().previews
    previews.mkdir(parents=True, exist_ok=True)
    for number in ("029", "035", "047"):
        name = f"model-{number}"
        depth = bake(DELIVERIES / number)
        save_previews(depth, previews, name)
        luminance = 255 - np.rint(depth * 255).astype(np.uint8)
        Image.fromarray(luminance).save(OUTPUT / f"{name}.bytes", format="PNG")


if __name__ == "__main__":
    main()
