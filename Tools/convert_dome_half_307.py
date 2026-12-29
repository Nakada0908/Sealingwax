"""307: 塗りつぶし形状160柄の半分（奇数番目80件）を深さ仕様 v1 のドーム型へ再生成する。

python3 -B Tools/convert_dome_half_307.py
"""

from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage


OUTPUT = Path(__file__).resolve().parents[1] / "Assets/WaxFluidPrototype/Resources/HeadPatterns"
SIZE = 1024
PIXELS_PER_MM = SIZE / 25.0
STRUCT8 = np.ones((3, 3), dtype=bool)
FILLED_160 = [f"pattern-{i:03d}" for i in range(21, 41)] + [f"pattern-{i:03d}" for i in range(51, 191)]
DOME_80 = FILLED_160[0::2]


def convert_to_dome(lum_u8: np.ndarray) -> np.ndarray:
    depth_u8 = 255 - lum_u8.astype(np.int32)
    mask = depth_u8 >= 128
    if not mask.any():
        raise ValueError("マスクが空です")

    labels, _ = ndimage.label(mask, structure=STRUCT8)
    slices = ndimage.find_objects(labels)
    heights = np.zeros((SIZE, SIZE), dtype=np.float64)
    global_peak = float(depth_u8[mask].max()) / 255.0

    for component_id, sl in enumerate(slices, 1):
        cm_tight = labels[sl] == component_id
        sub_depth = depth_u8[sl]
        eroded = ndimage.binary_erosion(cm_tight, iterations=4)
        if eroded.any():
            level = float(np.median(sub_depth[eroded])) / 255.0
        else:
            level = global_peak

        padded = np.pad(cm_tight, 1, mode="constant", constant_values=False)
        dist = ndimage.distance_transform_edt(padded)[1:-1, 1:-1] / PIXELS_PER_MM
        diameter = 2.0 * float(dist.max())
        if diameter >= 3.2:
            slope = 1.7
        elif diameter >= 1.6:
            slope = 0.9
        else:
            slope = 0.8

        t = np.minimum(dist[cm_tight] / slope, 1.0)
        dome = 0.5 - 0.5 * np.cos(np.pi * t)
        heights[sl][cm_tight] = level * (0.30 + 0.70 * dome)

    raised = heights > 0
    smoothed = ndimage.gaussian_filter(heights, sigma=1.2)
    smoothed[~raised] = 0.0
    normalized = smoothed / smoothed.max() * global_peak
    out_depth = np.clip(np.rint(normalized * 255.0), 0, 255).astype(np.uint8)
    return 255 - out_depth


def main() -> None:
    if len(FILLED_160) != 160 or len(DOME_80) != 80:
        raise RuntimeError(f"対象件数が不正です: filled={len(FILLED_160)} dome={len(DOME_80)}")

    for pattern_id in DOME_80:
        path = OUTPUT / f"{pattern_id}.bytes"
        with Image.open(path) as image:
            if image.mode != "L" or image.size != (SIZE, SIZE):
                raise ValueError(f"{path}: 1024x1024 L モード PNG が必要です ({image.mode}, {image.size})")
            lum_u8 = np.asarray(image)

        out_lum = convert_to_dome(lum_u8)
        Image.fromarray(out_lum, mode="L").save(path, format="PNG")

    print(f"Converted {len(DOME_80)} patterns to dome profile.")


if __name__ == "__main__":
    main()
