"""Run with Python 3 and NumPy from any directory.

CPU model of the liquid pour passes in WaxFluid.compute (all-pairs neighbors,
double precision). The head is inactive. Each fresh 12-particle drop starts
at the 75° spoon lip at 80°C, with the spoon held at 85°C. The second drop is
released 0.75 s later from the given horizontal spoon offset. Each drop's
temperature is sampled as a cohort at its first tray or pool contact. Merging
is a liquid pair inside the 1.50 mm support radius once the first drop has
reached the tray, sampled for 1.5 s after the second release.
"""

from itertools import product
from math import cos, log, radians, sin
from pathlib import Path
import re

import numpy as np


ASSETS = Path(__file__).resolve().parents[1] / "Assets" / "WaxFluidPrototype"
THERMAL = (ASSETS / "WaxThermalModel.cs").read_text(encoding="utf-8")
FLUID = (ASSETS / "WaxFluidSimulation.cs").read_text(encoding="utf-8")


def number(source, name):
    return float(re.search(rf"\b{name} = ([\d.]+)f?;", source)[1])


AMBIENT = number(THERMAL, "AmbientTemperature")
AIR = number(THERMAL, "DefaultAirCooling")
BULK = number(THERMAL, "DefaultBulkCooling")
SOLID = number(THERMAL, "SolidificationTemperature")
INITIAL = number(THERMAL, "InitialWaxTemperature")
LIMIT = number(THERMAL, "DefaultTemperatureLimit")
LEGACY_AIR = number(THERMAL, "LegacyAirExchange")
SPOON_EXCHANGE = number(THERMAL, "SpoonExchange")
FLOOR = number(THERMAL, "MinimumViscosity")
CAP = number(THERMAL, "MaximumViscosity")
REFERENCE_TEMPERATURE = number(THERMAL, "ReferenceTemperature")
RUNNY_SCALE = number(THERMAL, "RunnyViscosityTemperatureScale")
TENACIOUS_SCALE = number(THERMAL, "TenaciousViscosityTemperatureScale")
RUNNY, TENACIOUS = map(float, re.search(
    r"ReferenceViscosity\(WaxKind kind\) => kind == WaxKind.Runny \? ([\d.]+)f : ([\d.]+)f;", THERMAL
).groups())

STEP = 1 / float(re.search(r"StepSeconds = 1f / ([\d.]+)f;", FLUID)[1])
ITERATIONS = int(number(FLUID, "Iterations"))
SPACING = number(FLUID, "Spacing")
SUPPORT = 2 * SPACING
CONTACT = number(FLUID, "PreviousSpacing")
RADIUS = SPACING * (0.53 / CONTACT)
BOWL_RADIUS = number(FLUID, "SpoonRadius")
BOWL_HEIGHT = number(FLUID, "SpoonBaseHeight")
CURVATURE = number(FLUID, "SpoonCurvature")
SPOON_DAMPING = number(FLUID, "DefaultSpoonCorrectionDamping")
TILT = radians(75)
ROTATION = np.array([[cos(TILT), sin(TILT), 0], [-sin(TILT), cos(TILT), 0], [0, 0, 1]])
LIFT = BOWL_RADIUS * sin(TILT)
REST_DENSITY = sum(max(0, 1 - (x*x + y*y + z*z) / 4)**3 for x, y, z in product(range(-2, 3), repeat=3))
GRADIENT_SCALE = -45 * 64 / (315 * SUPPORT * REST_DENSITY)


def viscosity(temperature, scale, reference=TENACIOUS):
    return np.clip(reference * np.exp((REFERENCE_TEMPERATURE - temperature) / scale), FLOOR, CAP)


def spoon_floor(xz):
    r2 = np.sum(xz*xz, axis=1)
    return BOWL_HEIGHT + CURVATURE * r2 + RADIUS * np.sqrt(1 + 4 * CURVATURE**2 * r2)


def spoon_normal(xz):
    slope = 2 * CURVATURE * xz
    slope *= 1 + 2 * RADIUS * CURVATURE / np.sqrt(1 + np.sum(slope*slope, axis=1, keepdims=True))
    normal = np.column_stack((-slope[:, 0], np.ones(len(xz)), -slope[:, 1]))
    return normal / np.linalg.norm(normal, axis=1, keepdims=True)


def smoothstep(value):
    t = np.clip((value - 0.08) / 0.12, 0, 1)
    return t*t*(3 - 2*t)


class PourProbe:
    def __init__(self, scale, tray_rate):
        self.scale = scale
        self.tray_rate = tray_rate
        self.positions = np.empty((0, 3))
        self.velocities = np.empty((0, 3))
        self.temperatures = np.empty(0)
        self.contained = np.empty(0, dtype=bool)
        self.exposure = np.empty(0)
        self.origin = np.array([LIFT, LIFT, 0]) + np.array([0, BOWL_HEIGHT, 0])

    def to_local(self, positions):
        return (positions - self.origin) @ ROTATION.T + [0, BOWL_HEIGHT, 0]

    def to_world(self, local):
        return (local - [0, BOWL_HEIGHT, 0]) @ ROTATION + self.origin

    def append(self, positions, temperature, contained, velocities):
        self.positions = np.vstack((self.positions, positions))
        self.velocities = np.vstack((self.velocities, velocities))
        self.temperatures = np.append(self.temperatures, np.full(len(positions), temperature))
        self.contained = np.append(self.contained, np.full(len(positions), contained))
        self.exposure = np.append(self.exposure, np.zeros(len(positions)))

    def emit(self, offset):
        assert not self.contained.any(), "Previous wax must have cleared the spoon before moving it"
        self.origin[0] = LIFT + offset
        # Two inward rows, two layers and three columns across the lip.
        x, y, z = np.array(list(product(range(2), range(2), range(-1, 2)))).T * SPACING
        x += -BOWL_RADIUS + RADIUS + 0.06
        local = np.column_stack((x, y + spoon_floor(np.column_stack((x, z))), z))
        self.append(self.to_world(local), INITIAL, True, np.zeros_like(local))

    def project(self, positions, liquid):
        positions[liquid, 1] = np.maximum(positions[liquid, 1], RADIUS)
        ids = np.flatnonzero(self.contained & liquid)
        local = self.to_local(positions[ids])
        xz = local[:, ::2]
        distance = np.linalg.norm(xz, axis=1)
        limit = BOWL_RADIUS - RADIUS
        edge = xz * np.minimum(1, limit / np.maximum(distance, 0.0001))[:, None]
        pours = (distance > limit) & (local[:, 0] < 0)
        self.contained[ids[pours]] = False
        local[pours, 1] = np.maximum(local[pours, 1], spoon_floor(edge[pours]))
        local[~pours, ::2] = edge[~pours]
        normal = spoon_normal(edge[~pours])
        penetration = np.maximum(0, spoon_floor(edge[~pours]) - local[~pours, 1])
        local[~pours] += (penetration * normal[:, 1])[:, None] * normal
        local[~pours, 1] = np.maximum(local[~pours, 1], spoon_floor(local[~pours, ::2]))
        positions[ids] = self.to_world(local)
        positions[liquid, 1] = np.maximum(positions[liquid, 1], RADIUS)

    def step(self):
        local = self.to_local(self.positions)
        tray = self.tray_rate * np.clip(1 - (self.positions[:, 1] - RADIUS) / CONTACT, 0, 1)
        spoon = SPOON_EXCHANGE * np.clip(1 - (local[:, 1] - spoon_floor(local[:, ::2])) / CONTACT, 0, 1)
        rate = np.where(self.contained, LEGACY_AIR + spoon, BULK + (AIR - BULK) * self.exposure + tray)
        target = AMBIENT + np.where(self.contained, spoon * (LIMIT - AMBIENT) / rate, 0)
        self.temperatures = target + (self.temperatures - target) * np.exp(-rate * STEP)
        liquid = self.temperatures > SOLID  # All probes cool monotonically once poured.
        predicted = self.positions.copy()
        predicted[liquid] += STEP * (self.velocities[liquid] - [0, 180 * STEP, 0])
        self.project(predicted, liquid)
        spoon_velocity = (predicted - self.positions) / STEP

        for _ in range(ITERATIONS):
            offset, distance, weight = self.neighbors(predicted)
            gradient = (GRADIENT_SCALE * np.maximum(0, 1 - distance / SUPPORT)**2
                        / np.maximum(distance, 0.0001))[:, :, None] * offset
            gradient_squares = np.sum(gradient[:, liquid]**2, axis=(1, 2)) + np.sum(gradient.sum(axis=1)**2, axis=1)
            compression = np.maximum(0, (1 + weight.sum(axis=1)) / REST_DENSITY - 1)
            lambdas = np.where(liquid, -compression / (gradient_squares + 0.015), 0)
            repulsion = -0.006 * SPACING**2 * (weight / 0.91**3)**4
            cohesion = 0.75 * SPACING**2 * np.clip((distance / SPACING - 0.95) / 0.45, 0, 1)
            pressure = lambdas[:, None] + lambdas + repulsion + cohesion
            correction = (pressure[:, :, None] * gradient).sum(axis=1)
            correction *= np.minimum(1, 0.4 * SPACING / np.maximum(np.linalg.norm(correction, axis=1), 0.0001))[:, None]
            correction[self.contained] *= 1 - 0.75 * SPOON_DAMPING
            candidate = predicted[liquid] + correction[liquid]
            for solid in predicted[~liquid]:
                delta = candidate - solid
                gap = np.linalg.norm(delta, axis=1)
                normal = np.where(gap[:, None] > 0.0001, delta / np.maximum(gap[:, None], 0.0001), [0, 1, 0])
                candidate += np.maximum(0, 2 * RADIUS - gap)[:, None] * normal
            predicted[liquid] = candidate
            self.project(predicted, liquid)

        velocity = (predicted - self.positions) / STEP
        velocity[self.contained] += SPOON_DAMPING * (spoon_velocity[self.contained] - velocity[self.contained])
        offset, _, weight = self.neighbors(predicted)
        weight_sum = weight.sum(axis=1, keepdims=True)
        reach = -weight[:, :, None] * offset
        scale = np.maximum(1, weight_sum) * SPACING
        open_positive = 1 - smoothstep(np.maximum(0, reach).sum(axis=1) / scale)
        open_negative = 1 - smoothstep(np.maximum(0, -reach).sum(axis=1) / scale)
        open_negative[:, 1] *= np.clip((predicted[:, 1] - RADIUS) / SPACING, 0, 1)
        exposed = liquid & ~self.contained
        self.exposure[exposed] = np.maximum(open_positive, open_negative).max(axis=1)[exposed]

        mu = viscosity(self.temperatures, self.scale)[:, None]
        exchange = weight @ velocity - weight_sum * velocity
        velocity = (velocity + mu * exchange / (1 + weight_sum)) * np.power([0.78, 0.92, 0.78], mu / 0.42)
        local = self.to_local(predicted)
        floor_gap = np.where(self.contained, local[:, 1] - spoon_floor(local[:, ::2]), predicted[:, 1] - RADIUS)
        contact = floor_gap < 0.001
        normal = np.where(self.contained[:, None], spoon_normal(local[:, ::2]) @ ROTATION, [0, 1, 0])
        speed = (velocity * normal).sum(axis=1, keepdims=True)
        velocity[contact] = (0.68 * (velocity - speed * normal) + np.maximum(0, speed) * normal)[contact]
        self.velocities = np.where(liquid[:, None], velocity, 0)
        self.positions = predicted

    @staticmethod
    def neighbors(positions):
        offset = positions[:, None] - positions[None, :]
        distance2 = np.sum(offset * offset, axis=2)
        weight = np.maximum(0, 1 - distance2 / SUPPORT**2)**3
        np.fill_diagonal(weight, 0)
        return offset, np.sqrt(distance2), weight


def pour(scale, tray_rate, offset):
    probe = PourProbe(scale, tray_rate)
    probe.emit(0)
    count = len(probe.positions)
    landing = np.full((2, count), np.nan)
    nearest = float("inf")
    delay = round(0.75 / STEP)
    for step in range(delay + round(1.5 / STEP)):
        if step == delay:
            probe.emit(offset)
        probe.step()
        on_tray = ~probe.contained & (probe.positions[:, 1] <= RADIUS + 0.001)
        if np.isnan(landing[0, 0]) and on_tray[:count].any():
            landing[0] = probe.temperatures[:count]
        if step < delay or np.isnan(landing[0, 0]):
            continue
        wet = ~probe.contained & (probe.temperatures > SOLID)
        pool = probe.positions[:count][wet[:count]]
        drop = probe.positions[count:][wet[count:]]
        if len(pool) and len(drop):
            nearest = min(nearest, np.linalg.norm(pool[:, None] - drop[None, :], axis=2).min())
        # A drop can land on the pool without touching the tray itself.
        if np.isnan(landing[1, 0]) and (on_tray[count:].any() or nearest < SUPPORT):
            landing[1] = probe.temperatures[count:]
    return landing, nearest


def warm_travel(scale):
    probe = PourProbe(scale, 0)
    probe.append([[0., 12., 0.]], 75, False, [[16., 0., 0.]])
    travel = 0
    while probe.temperatures[0] >= 72:
        travel = probe.positions[0, 0]
        probe.step()
    return travel


def main():
    former_scale = 20
    temperatures = np.array([74., 72.5])
    old_mu = viscosity(temperatures, former_scale)
    new_mu = viscosity(temperatures, TENACIOUS_SCALE)
    runny_mu = viscosity(temperatures, RUNNY_SCALE, RUNNY)
    cap_temperature = REFERENCE_TEMPERATURE - TENACIOUS_SCALE * log(CAP / TENACIOUS)
    print(f"Tenacious/GlitterTenacious μ at 74/72.5°C: {old_mu} → {new_mu}; cap at {cap_temperature:.4f}°C")
    print(f"Runny μ at 74/72.5°C: {runny_mu}")
    curve_pass = (np.allclose(new_mu, [0.697, 0.724], rtol=0, atol=0.0005)
                  and np.allclose(runny_mu, [0.216, 0.233], rtol=0, atol=0.0005)
                  and RUNNY_SCALE == 20 and np.isclose(cap_temperature, 62.04, atol=0.005)
                  and np.allclose(viscosity(np.array([50, 80, 250]), TENACIOUS_SCALE), [0.94, 0.60, 0.03]))
    old_travel, new_travel = (warm_travel(scale) for scale in (former_scale, TENACIOUS_SCALE))
    print(f"Tenacious 75→72°C travel after 16 mm/s kick: {old_travel:.4f} → {new_travel:.4f} mm")
    all_land_liquid = True
    print(f"Nearest liquid-pair cutoff: < {SUPPORT:.2f} mm")
    for substrate in ("SiliconeMat", "Marble"):
        tray_rate = number(THERMAL, f"Default{substrate}Exchange")
        for scale in (former_scale, TENACIOUS_SCALE):
            distances = []
            for offset in (0., 1.5, 3., 4.5):
                landing, nearest = pour(scale, tray_rate, offset)
                all_land_liquid &= bool(np.all(landing > SOLID))
                distances.append(f"{offset:.1f} mm: {'PASS' if nearest < SUPPORT else 'FAIL'} {nearest:.3f} mm")
                if offset == 0:
                    first = landing[0]
                    print(f"{substrate} {scale:g}°C scale: first stream landing {first.mean():.3f}°C, "
                          f"μ={viscosity(first, scale).mean():.6f} ({np.count_nonzero(first > SOLID)}/{len(first)} liquid)")
            print("  " + ", ".join(distances))
    passed = curve_pass and all_land_liquid and new_travel > old_travel > 0
    print(f"05-1 CPU viscosity/flow check: {'PASS' if passed else 'FAIL'} "
          f"(curve={curve_pass}, all drops landed liquid={all_land_liquid}, longer warm travel={new_travel > old_travel})")
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
