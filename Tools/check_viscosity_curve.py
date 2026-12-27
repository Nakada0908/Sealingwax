"""Run with Python 3 and NumPy from any directory.

CPU model of the liquid pour passes in WaxFluid.compute (all-pairs neighbors,
double precision). The head is inactive. Each fresh 12-particle drop starts
at the 75° spoon lip at 80°C (at spoon equilibrium for the high-melting
waxes), with the spoon held at the default limit. The second drop is
released 0.75 s later from the given horizontal spoon offset. Each drop's
temperature is sampled as a cohort at its first tray or pool contact. Merging
is a liquid pair inside the 1.50 mm support radius once the first drop has
reached the tray, sustained for at least 0.1 s in the 1.5 s after the second release.
Isolated poured particles also receive a 16 mm/s kick on marble and in flight
to check horizontal damping separately from neighbor interactions.
The cooling checks follow 80°C and fully heated drops on marble, bound cooling
time for an unexposed preset core and compare 05-3 single-particle contact times.
The spoon heating check holds particles at three fixed heights to isolate heat
transfer. The Unity spoon check covers the moving, gradually emitted batch.
11-1 also checks the low rim and the time/temperature limits on fresh-pour slip.
14 checks emission rates. Pass --bubble-traces DIR to replay the 5,000-particle
CPU model's 0.csv, 4.csv and 10.csv candidate logs from bubble-count-14-cpu.zip.
15 compares cooling after pouring and symmetric conduction independently.
22 checks the finite tray, the setting interval, a 6-layer disk and successive pours.
Release estimates use a separate, stationary 5,000-particle thermal model.
"""

import argparse
import csv
from functools import lru_cache
from itertools import product
from math import cos, expm1, radians, sin
from pathlib import Path
import re
from typing import NamedTuple

import numpy as np


ASSETS = Path(__file__).resolve().parents[1] / "Assets" / "WaxFluidPrototype"
THERMAL = (ASSETS / "WaxThermalModel.cs").read_text(encoding="utf-8")
FLUID = (ASSETS / "WaxFluidSimulation.cs").read_text(encoding="utf-8")
SHADER = (ASSETS / "WaxFluid.compute").read_text(encoding="utf-8")


def number(source, name):
    return float(re.search(rf"\b{name} = ([\d.]+)f?;", source)[1])


def vector3(source, name):
    values = re.search(rf"\b{name} = new\(([^)]+)\);", source)[1]
    return np.array([float(value.strip().removesuffix("f")) for value in values.split(",")])


AMBIENT = number(THERMAL, "AmbientTemperature")
COOLING_TAIL_TEMPERATURE = number(THERMAL, "CoolingTailTemperature")
COOLING_TAIL_SPEED = number(THERMAL, "CoolingTailSpeed")
SOLIDIFICATION_OFFSET = number(THERMAL, "SolidificationOffset")
AIR = number(THERMAL, "DefaultAirCooling")
BULK = number(THERMAL, "DefaultBulkCooling")
MARBLE = number(THERMAL, "DefaultMarbleExchange")
SILICONE = number(THERMAL, "DefaultSiliconeMatExchange")
FRESH_AIR = number(THERMAL, "FreshAirCooling")
SLOW_OFFSET = number(THERMAL, "FreshSlowOffset")
HOT_OFFSET = number(THERMAL, "FreshHotOffset")
AIR_FACTOR = number(THERMAL, "FreshAirFactor")
BASE_FACTOR = number(THERMAL, "FreshBaseFactor")
BASE_INITIAL = number(THERMAL, "DefaultBaseTemperature")
BASE_RATIO = number(THERMAL, "DefaultBaseCapacityRatio")
BASE_COOLING = number(THERMAL, "DefaultBaseCooling")
HEAT_SCALE = number(THERMAL, "BaseHeatScale")
BEADS = (ASSETS / "WaxBeadMelting.cs").read_text(encoding="utf-8")
BATCH = int(number(BEADS, "BeadsPerBatch") * number(BEADS, "ParticlesPerBead"))
DOUBLE_PRESS = (ASSETS / "WaxFluidSimulation.DoublePress.cs").read_text(encoding="utf-8")
HEAT_LIMIT = (2**31 - 1) // (BATCH + int(number(DOUBLE_PRESS, "BackgroundParticles")))
HEAD = number(THERMAL, "DefaultHeadExchange")
INITIAL = number(THERMAL, "InitialWaxTemperature")
LIMIT = number(THERMAL, "DefaultTemperatureLimit")
LEGACY_AIR = number(THERMAL, "LegacyAirExchange")
SPOON_EXCHANGE = number(THERMAL, "SpoonExchange")
SPOON_HEATING = number(THERMAL, "DefaultSpoonHeatingExchange")
SPOON_COOLING = number(THERMAL, "SpoonCoolingExchange")
FLOOR = number(THERMAL, "MinimumViscosity")
CAP = number(THERMAL, "MaximumViscosity")
REFERENCE_TEMPERATURE = number(THERMAL, "ReferenceTemperature")

STEP = 1 / float(re.search(r"StepSeconds = 1f / ([\d.]+)f;", FLUID)[1])
ITERATIONS = int(number(FLUID, "Iterations"))
SPACING = number(FLUID, "Spacing")
SUPPORT = 2 * SPACING
GRID_MIN = vector3(FLUID, "GridMin")
GRID_MAX = vector3(FLUID, "GridMax")
GRID_SIZE = np.ceil((GRID_MAX - GRID_MIN) / SUPPORT).astype(int)
CONTACT = number(FLUID, "PreviousSpacing")
RADIUS = SPACING * (0.53 / CONTACT)
BOWL_RADIUS = number(FLUID, "SpoonRadius")
BOWL_HEIGHT = number(FLUID, "SpoonBaseHeight")
CURVATURE = number(FLUID, "SpoonCurvature")
SPOON_DAMPING = number(FLUID, "DefaultSpoonCorrectionDamping")
NORMAL_SPOON_ADHESION = number(FLUID, "NormalSpoonWallAdhesion")
FLUORINE_SPOON_ADHESION = number(FLUID, "FluorineSpoonWallAdhesion")
POURED_RETENTION = number(SHADER, "PouredHorizontalRetention")
FRESH_SECONDS = number(SHADER, "FreshPourSeconds")
FRESH_RETENTION = number(FLUID, "DefaultFreshFloorRetention")
WETTING_SPREAD = number(FLUID, "DefaultWettingSpread")
PRE_PRESS_WETTING_SPREAD = number(FLUID, "PrePressWettingSpread")
PRESS_WINDOW_COOLING_SCALE = number(FLUID, "PressWindowCoolingScale")
STIRRER_MAX_STEP_DISPLACEMENT_SPACING = number(FLUID, "StirrerMaxStepDisplacementSpacing")
SPATULA_MAX_STEP_DISPLACEMENT_SPACING = number(FLUID, "SpatulaMaxStepDisplacementSpacing")
STIRRER_GRIP_FADE_START_NEIGHBORS = int(number(FLUID, "StirrerGripFadeStartNeighbors"))
STIRRER_GRIP_FADE_END_NEIGHBORS = int(number(FLUID, "StirrerGripFadeEndNeighbors"))
STIRRER_GRIP_FADE_FLOOR = number(FLUID, "StirrerGripFadeFloor")
ROD_STIRRER_DRAG = number(FLUID, "StirrerDrag")
SPATULA_STIRRER_DRAG = number(FLUID, "SpatulaStirrerDrag")
RIM_TARGET = number(FLUID, "PourRimTargetX")
TILT = radians(75)
ROTATION = np.array([[cos(TILT), sin(TILT), 0], [-sin(TILT), cos(TILT), 0], [0, 0, 1]])
LIFT = BOWL_RADIUS * sin(TILT)
REST_DENSITY = sum(max(0, 1 - (x*x + y*y + z*z) / 4)**3 for x, y, z in product(range(-2, 3), repeat=3))
GRADIENT_SCALE = -45 * 64 / (315 * SUPPORT * REST_DENSITY)


class Wax(NamedTuple):
    melting: float
    reference: float
    scale: float

    @property
    def solid(self):
        return self.melting - SOLIDIFICATION_OFFSET

    def viscosity(self, temperature):
        return np.clip(self.reference * np.exp((REFERENCE_TEMPERATURE - temperature) / self.scale), FLOOR, CAP)


def wax_parameters():
    kinds = set(re.findall(r"\w+", re.search(r"enum WaxKind\s*\{([^}]+)\}", THERMAL)[1]))
    values = {}
    for labels, melt, mu, scale in re.findall(
            r"(WaxKind\.\w+(?:\s+or\s+WaxKind\.\w+)*)\s*=>\s*\(([\d.]+)f,\s*([\d.]+)f,\s*([\d.]+)f\)", THERMAL):
        for name in re.findall(r"WaxKind\.(\w+)", labels):
            values[name] = Wax(float(melt), float(mu), float(scale))
    if values.keys() != kinds:
        raise ValueError(f"WaxKind and thermal parameters disagree: {kinds ^ values.keys()}")
    return values


def spoon_floor(xz):
    r2 = np.sum(xz*xz, axis=1)
    return BOWL_HEIGHT + CURVATURE * r2 + RADIUS * np.sqrt(1 + 4 * CURVATURE**2 * r2)


def spoon_shift(angle):
    a = BOWL_RADIUS - RADIUS
    h = spoon_floor(np.array([[a, 0.]]))[0] - BOWL_HEIGHT
    rim = (BOWL_RADIUS - h) * np.sin(angle) - a * np.cos(angle)
    approach = np.maximum(0., rim - RIM_TARGET + SUPPORT)
    correction = np.where(approach < 2 * SUPPORT, approach**2 / (4 * SUPPORT), rim - RIM_TARGET)
    return rim, correction


def check_spoon_pose():
    angles = np.arange(76)
    before, correction = spoon_shift(np.radians(angles))
    after = before - correction
    passed = (correction[0] == 0 and np.all(correction >= 0)
              and np.all(np.diff(after) >= -1e-9)
              and np.ptp(after[64:]) < np.ptp(before[64:]) and np.isclose(after[-1], RIM_TARGET))
    print(f"11-1 spoon pose: {'PASS' if passed else 'FAIL'} shift at 0° {-correction[0]:.3f} mm, "
          f"64–75° sweep {np.ptp(before[64:]):.3f} → {np.ptp(after[64:]):.3f} mm, "
          f"75° rim {before[-1]:.3f} → {after[-1]:.3f} mm")
    return passed


def cooling_tail(temperature, target, after, seconds):
    # Additional loss to ambient, using the unscaled step and only on cooling.
    tail = np.maximum(AMBIENT, np.minimum(after, temperature - COOLING_TAIL_SPEED * seconds))
    return np.where((temperature <= COOLING_TAIL_TEMPERATURE) & (target < temperature), tail, after)


def spoon_exchange(temperature, spoon_temperature, gap, seconds):
    spoon_temperature = min(spoon_temperature, LIMIT)
    contact = np.where(spoon_temperature > temperature, 1., np.clip(1 - gap / CONTACT, 0, 1))
    rate = LEGACY_AIR + SPOON_EXCHANGE * contact
    target = AMBIENT + (spoon_temperature - AMBIENT) * SPOON_EXCHANGE * contact / rate
    after = np.minimum(LIMIT, target + (temperature - target) * np.exp(-rate * seconds))
    return cooling_tail(temperature, target, after, seconds)


def check_spoon_heating(melting):
    gaps = SPACING * np.arange(3)
    # Fresh melt in a hot bowl, then a separate cooling control with a room-temperature bowl.
    warm = spoon_exchange(melting, LIMIT, gaps, 3.)
    cool = spoon_exchange(INITIAL, AMBIENT, gaps, 0.5)
    # Former contact-only model. Heating should match its bottom layer and cooling every layer.
    contact_rate = SPOON_EXCHANGE * np.clip(1 - gaps / CONTACT, 0, 1)
    rate = LEGACY_AIR + contact_rate
    target = (AMBIENT * LEGACY_AIR + LIMIT * contact_rate) / rate
    old_warm = target + (melting - target) * np.exp(-rate * 3.)
    old_cool = AMBIENT + (INITIAL - AMBIENT) * np.exp(-rate * 0.5)
    passed = (np.all(warm >= INITIAL) and np.all(warm <= LIMIT)
              and np.allclose(warm, old_warm[0]) and np.allclose(cool, old_cool))
    print(f"05-1 spoon heating: {'PASS' if passed else 'FAIL'} at gaps {gaps} mm, "
          f"hot spoon (3 s) {old_warm} → {warm} °C, cold spoon (0.5 s) {cool} °C")
    return passed


def check_spoon_heat_cycle(solid):
    # Mirror WaxBeadMelting.Step: the level spoon heats, then cools after leaving the furnace.
    heated = LIMIT + (AMBIENT - LIMIT) * np.exp(-SPOON_HEATING * 15.)
    stopped = AMBIENT + (heated - AMBIENT) * np.exp(-SPOON_COOLING * 5.)
    gaps = np.array([0., 2 * CONTACT])
    wax = np.full(2, heated)
    freeze = np.full(2, np.nan)
    for step in range(1, int(30 / STEP) + 1):
        spoon = AMBIENT + (heated - AMBIENT) * np.exp(-SPOON_COOLING * step * STEP)
        wax = spoon_exchange(wax, spoon, gaps, STEP)
        freeze[np.isnan(freeze) & (wax <= solid)] = step * STEP
    passed = (SPOON_HEATING == 0.6 and SPOON_COOLING == 0.06
              and AMBIENT < stopped < heated < LIMIT
              and np.isclose((stopped - AMBIENT) / (heated - AMBIENT), np.exp(-SPOON_COOLING * 5.))
              and np.isfinite(freeze).all() and freeze[0] < freeze[1])
    print(f"113 spoon heat cycle: {'PASS' if passed else 'FAIL'} "
          f"15 s heat {heated:.2f} °C → 5 s away {stopped:.2f} °C; "
          f"wall/core reach {solid:g} °C at {freeze[0]:.2f}/{freeze[1]:.2f} s")
    return passed


def spoon_normal(xz):
    slope = 2 * CURVATURE * xz
    slope *= 1 + 2 * RADIUS * CURVATURE / np.sqrt(1 + np.sum(slope*slope, axis=1, keepdims=True))
    normal = np.column_stack((-slope[:, 0], np.ones(len(xz)), -slope[:, 1]))
    return normal / np.linalg.norm(normal, axis=1, keepdims=True)


def smoothstep(low, high, value):
    t = np.clip((value - low) / (high - low), 0, 1)
    return t*t*(3 - 2*t)


def cooling_rates(t, melting, exposure, tray, contact, fresh):
    warm = smoothstep(SLOW_OFFSET, HOT_OFFSET, t - melting)
    air = BULK + (np.where(fresh, max(BULK, FRESH_AIR), AIR) - BULK) * exposure
    return (air * np.where(fresh, AIR_FACTOR + (1 - AIR_FACTOR) * warm, 1.),
            tray * contact * np.where(fresh, BASE_FACTOR + (1 - BASE_FACTOR) * warm, 1.))


def thermal_exchange(t, base, external, contact, heat=0., ratio=BASE_RATIO, cooling=BASE_COOLING, scale=1.):
    # Integrate at the previous tray temperature. Only the tray's share of
    # the heat goes into the signed integer accumulator, including reverse flow.
    rate = external + contact
    target = AMBIENT + ((base - AMBIENT) * contact + heat) / rate
    thermal_step = STEP * scale
    x = rate * thermal_step
    after = np.minimum(LIMIT, target + (t - target) * np.exp(-x))
    after = cooling_tail(t, target, after, STEP)
    mean = t + (target - t) * x * (0.5 - x * (1/6 - x/24))
    units = np.rint((mean - base) * contact * thermal_step * HEAT_SCALE)
    total = np.clip(units, -HEAT_LIMIT, HEAT_LIMIT).sum(dtype=np.int64)
    base += total / (HEAT_SCALE * BATCH * ratio)
    base = AMBIENT + (base - AMBIENT) * np.exp(-cooling * STEP)
    return after, np.clip(base, AMBIENT, LIMIT)


def thermal_links(positions, contained):
    weight = PourProbe.neighbors(positions)[2]
    weight[contained[:, None] != contained] = 0
    sums = np.maximum(1, weight.sum(axis=1))
    return weight / np.maximum.outer(sums, sums)


def conduct(temperatures, links, conduction):
    return temperatures + conduction * STEP * (links * (temperatures - temperatures[:, None])).sum(axis=1)


class PourProbe:
    def __init__(self, wax, tray_rate, timed=True, conduction=0., wetting_spread=None):
        self.wax = wax
        self.tray_rate = tray_rate
        self.base = BASE_INITIAL
        self.timed = timed
        self.conduction = conduction
        self.wetting_spread = WETTING_SPREAD if wetting_spread is None else wetting_spread
        self.positions = np.empty((0, 3))
        self.velocities = np.empty((0, 3))
        self.temperatures = np.empty(0)
        self.contained = np.empty(0, dtype=bool)
        self.solid = np.empty(0, dtype=bool)
        self.exposure = np.empty(0)
        self.remaining = np.empty(0)
        self.origin = np.array([LIFT - spoon_shift(TILT)[1], BOWL_HEIGHT + LIFT, 0])

    def to_local(self, positions):
        return (positions - self.origin) @ ROTATION.T + [0, BOWL_HEIGHT, 0]

    def to_world(self, local):
        return (local - [0, BOWL_HEIGHT, 0]) @ ROTATION + self.origin

    def append(self, positions, temperature, contained, velocities):
        self.positions = np.vstack((self.positions, positions))
        self.velocities = np.vstack((self.velocities, velocities))
        self.temperatures = np.append(self.temperatures, np.full(len(positions), temperature))
        self.contained = np.append(self.contained, np.full(len(positions), contained))
        self.solid = np.append(self.solid, np.full(len(positions), temperature <= self.wax.solid))
        self.exposure = np.append(self.exposure, np.zeros(len(positions)))
        self.remaining = np.append(self.remaining, np.zeros(len(positions)))

    def emit(self, offset, temperature=INITIAL):
        assert not self.contained.any(), "Previous wax must have cleared the spoon before moving it"
        self.origin[0] = LIFT - spoon_shift(TILT)[1] + offset
        # Two inward rows, two layers and three columns across the lip.
        x, y, z = np.array(list(product(range(2), range(2), range(-1, 2)))).T * SPACING
        x += -BOWL_RADIUS + RADIUS + 0.06
        local = np.column_stack((x, y + spoon_floor(np.column_stack((x, z))), z))
        self.append(self.to_world(local), temperature, True, np.zeros_like(local))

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

    def fresh_cooling(self):
        return self.timed & ((self.remaining > 0.5 * STEP) | (self.remaining < 0))

    def step(self):
        was_contained = self.contained.copy()
        if self.conduction:
            links = thermal_links(self.positions, self.contained)
            self.temperatures = conduct(self.temperatures, links, self.conduction)
        local = self.to_local(self.positions)
        contact = np.clip(1 - (self.positions[:, 1] - RADIUS) / SPACING, 0, 1)
        gap = local[:, 1] - spoon_floor(local[:, ::2])
        air, tray = cooling_rates(self.temperatures, self.wax.melting, self.exposure,
                                  self.tray_rate, contact * ~self.contained, self.fresh_cooling())
        cooled, self.base = thermal_exchange(self.temperatures, self.base, air, tray)
        self.temperatures = np.where(self.contained,
                                     spoon_exchange(self.temperatures, LIMIT, gap, STEP), cooled)
        self.solid |= self.temperatures <= self.wax.solid
        self.solid &= self.temperatures < self.wax.melting
        liquid = ~self.solid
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
            wet = liquid & ~self.contained
            gap = np.minimum.outer(predicted[:, 1], predicted[:, 1]) - RADIUS
            exposure = np.add.outer(self.exposure, self.exposure) * 0.5
            wetting = np.clip(1 - gap / SPACING, 0, 1) * smoothstep(0.10, 0.75, exposure)
            wetting *= wet[:, None] & wet[None, :]
            strength = 0.75 + (0.18 - 0.75) * wetting
            cohesion = strength * SPACING**2 * np.clip((distance / SPACING - 0.95) / 0.45, 0, 1)
            pressure = lambdas[:, None] + lambdas + repulsion + cohesion
            correction = (pressure[:, :, None] * gradient).sum(axis=1)
            correction[:, ::2] += self.wetting_spread * ((wetting * weight)[:, :, None] * offset[:, :, ::2]).sum(axis=1)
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
        outward = (weight[:, :, None] * offset).sum(axis=1) / (np.maximum(1, weight_sum) * SPACING)
        gap = np.where(outward[:, 1] < 0, predicted[:, 1] - RADIUS, CONTACT)
        outward[:, 1] *= np.clip(gap / SPACING, 0, 1)
        sparse = 1 - smoothstep(2.2, 3.15, weight_sum[:, 0])
        exposed = liquid & ~self.contained
        self.exposure[exposed] = np.maximum(sparse, smoothstep(0.10, 0.30, np.linalg.norm(outward, axis=1)))[exposed]

        mu = self.wax.viscosity(self.temperatures)[:, None]
        exchange = weight @ velocity - weight_sum * velocity
        drag = np.where(self.contained[:, None], 0.5, 1.0)
        retention = np.where(self.contained[:, None], [0.78, 0.92, 0.78],
                             [POURED_RETENTION, 0.92, POURED_RETENTION])
        velocity = (velocity + mu * exchange / (1 + weight_sum)) * np.power(retention, drag * mu / 0.42)
        local = self.to_local(predicted)
        floor_gap = np.where(self.contained, local[:, 1] - spoon_floor(local[:, ::2]), predicted[:, 1] - RADIUS)
        contact = floor_gap < 0.001
        normal = np.where(self.contained[:, None], spoon_normal(local[:, ::2]) @ ROTATION, [0, 1, 0])
        speed = (velocity * normal).sum(axis=1, keepdims=True)
        # Only positive slip timers count down. The negative sentinel keeps cooling
        # active but gives zero slip in smoothstep.
        counting = self.remaining > 0
        self.remaining[counting] -= STEP
        self.remaining[counting & (self.remaining <= 0.5 * STEP)] = -FRESH_SECONDS
        self.remaining[was_contained & ~self.contained] = FRESH_SECONDS
        self.remaining[~liquid] = 0
        fresh = (smoothstep(0, 0.5 * FRESH_SECONDS, self.remaining)
                 * smoothstep(self.wax.melting, self.wax.melting + 5, self.temperatures))
        floor_retention = np.where(self.contained, 0.68, 0.68 + (FRESH_RETENTION - 0.68) * fresh)
        velocity[contact] = (floor_retention[:, None] * (velocity - speed * normal)
                             + np.maximum(0, speed) * normal)[contact]
        self.velocities = np.where(liquid[:, None], velocity, 0)
        self.positions = predicted

    @staticmethod
    def neighbors(positions):
        offset = positions[:, None] - positions[None, :]
        distance2 = np.sum(offset * offset, axis=2)
        weight = np.maximum(0, 1 - distance2 / SUPPORT**2)**3
        np.fill_diagonal(weight, 0)
        return offset, np.sqrt(distance2), weight


def pour(wax, tray_rate, offset, temperature, timed=True, conduction=0.):
    probe = PourProbe(wax, tray_rate, timed, conduction)
    probe.emit(0, temperature)
    count = len(probe.positions)
    landing = np.full((2, count), np.nan)
    nearest = float("inf")
    consecutive = longest = 0
    delay = round(0.75 / STEP)
    for step in range(delay + round(1.5 / STEP)):
        if step == delay:
            probe.emit(offset, temperature)
        probe.step()
        on_tray = ~probe.contained & (probe.positions[:, 1] <= RADIUS + 0.001)
        if np.isnan(landing[0, 0]) and on_tray[:count].any():
            landing[0] = probe.temperatures[:count]
        if step < delay or np.isnan(landing[0, 0]):
            continue
        wet = ~probe.contained & ~probe.solid
        pool = probe.positions[:count][wet[:count]]
        drop = probe.positions[count:][wet[count:]]
        gap = np.linalg.norm(pool[:, None] - drop[None, :], axis=2).min(initial=np.inf)
        nearest = min(nearest, gap)
        consecutive = consecutive + 1 if gap < SUPPORT else 0
        longest = max(longest, consecutive)
        # A drop can land on the pool without touching the tray itself.
        if np.isnan(landing[1, 0]) and (on_tray[count:].any() or nearest < SUPPORT):
            landing[1] = probe.temperatures[count:]
    return landing, nearest, longest * STEP


def warm_travel(wax):
    probe = PourProbe(wax, 0)
    probe.append([[0., 12., 0.]], 75, False, [[16., 0., 0.]])
    travel = 0
    while probe.temperatures[0] >= 72:
        travel = probe.positions[0, 0]
        probe.step()
    return travel


def check_poured_travel(wax, temperature, expected):
    # Same independent X and Z kicks as 05-1 CheckPouredTravel. Only the first
    # particle experiences the tray's additional tangential damping.
    probe = PourProbe(wax, MARBLE)
    probe.append([[0., RADIUS, 0.], [0., 8., 0.]], temperature, False, [[16., 0., 0.], [0., 0., 16.]])
    for _ in range(round(0.1 / STEP)):
        probe.step()
    travel = probe.positions[[0, 1], [0, 2]]
    passed = np.all(np.abs(travel - expected) < 0.001)
    mu = wax.viscosity(temperature)
    drag = -np.log(POURED_RETENTION) * mu / (0.42 * STEP)
    print(f"05-1 poured travel at {temperature:g} °C: {'PASS' if passed else 'FAIL'} "
          f"initial free drag {drag:.2f}/s, marble/air at 0.1 s {travel} mm (expected {expected})")
    return passed


def check_fresh_floor(wax):
    drop = PourProbe(wax, MARBLE)
    drop.emit(0.)
    for _ in range(round(0.75 / STEP)):
        drop.step()
        if not drop.contained.all():
            break
    crossed = ~drop.contained
    started = (crossed.any() and np.all(drop.remaining[crossed] == FRESH_SECONDS)
               and np.all(drop.remaining[~crossed] == 0))

    def speeds(temperature):
        # Equal, isolated kicks for fresh, fading, expired and preset wax.
        # Hold viscosity equal while comparing the slip timer alone.
        probe = PourProbe(wax, MARBLE, timed=False)
        probe.append([[0., RADIUS, z] for z in (-6., -2., 2., 6.)], temperature, False, [[16., 0., 0.]] * 4)
        probe.remaining[:] = [FRESH_SECONDS, FRESH_SECONDS / 4, STEP, 0]
        probe.step()
        return probe.velocities[:, 0]

    hot = speeds(INITIAL)
    cold = speeds(wax.melting)
    passed = (started and hot[0] > hot[1] > hot[2] == hot[3] and np.allclose(cold, cold[0])
              and np.isclose(hot[0] / hot[3], FRESH_RETENTION / 0.68))
    print(f"11-1 fresh floor: {'PASS' if passed else 'FAIL'} "
          f"fresh/fading/expired/preset vx at {INITIAL:g} °C {hot}, at melt {cold} mm/s")
    return passed


def fixed_contact(start, end, tray, base=BASE_INITIAL, melting=None):
    # Isolated particle: the first preset step uses E=0. A fresh sample is
    # already exposed at landing. No head or spoon heat on this trajectory.
    t = np.array([start])
    fresh = melting is not None
    for step in range(1, round(40 / STEP) + 1):
        air, bed = cooling_rates(t, melting or 0., float(fresh or step > 1), tray, 1., fresh)
        t, base = thermal_exchange(t, base, air, bed)
        if t[0] <= end:
            return step, base
    raise ValueError("Single particle failed to freeze")


def check_post_landing_cooling(wax, temperature, timed):
    landing, mean, first, full, _, base, coldest = drop_balance(wax, temperature, timed, 0., MARBLE)
    # Full exposure and uninterrupted contact with a cold tray set a lower
    # bound. Allow one step for rounding and the tiny single-particle rise.
    earliest, _ = fixed_contact(coldest, wax.solid, MARBLE, melting=wax.melting if timed else None)
    passed = (0 < landing <= 1.5 and mean > wax.solid and first >= (earliest - 1) * STEP
              and 0 < first <= full <= 40 and BASE_INITIAL < base < BASE_INITIAL + 0.2)
    print(f"05-1 marble cooling from {temperature:.2f} °C timed={timed}: {'PASS' if passed else 'FAIL'} "
          f"landing mean {mean:.2f} °C, first/full {first:.3f}/{full:.3f} s "
          f"(full contact {earliest*STEP:.3f} s), tray {BASE_INITIAL:g}→{base:.4f} °C")
    return passed


def check_cooling_times(melting, solid):
    # All solidification thresholds are at or above 50°C, so first arrival at
    # those thresholds still uses the former exponential contact-free curves.
    surface_seconds = np.log((INITIAL - AMBIENT) / (solid - AMBIENT)) / AIR
    core = AMBIENT + (INITIAL - AMBIENT) * np.exp(-BULK * surface_seconds)
    # Preset wax only, away from the tray. Fresh pours use the slower rates below.
    max_seconds = np.log((LIMIT - AMBIENT) / (solid - AMBIENT)) / BULK
    # The core is cooling from liquid, so it can still flow below the melting point.
    # Item 129b scales item 98's 0.7x free-air rates by another 0.5 (0.35x total);
    # the former 0.08/s gap and 16 s upper bound therefore become 0.028/s and 16/0.35 s.
    passed = np.isclose(AIR - BULK, 0.028) and core > solid and max_seconds <= 16 / 0.35
    print(f"05-1 layers: {'PASS' if passed else 'FAIL'} surface freezes at {surface_seconds:.2f} s, "
          f"core then {core:.2f} °C, "
          f"{LIMIT:g}→{solid:g} °C bulk bound: {max_seconds:.2f} s")

    @lru_cache(None)
    def freeze_steps(temperature, tray):
        return fixed_contact(temperature, solid, tray)[0]

    for substrate, tray, rate in (("marble", MARBLE, AIR + MARBLE),
                                  ("silicone", SILICONE, AIR + SILICONE)):
        seconds = freeze_steps(INITIAL, tray) * STEP
        expected = np.log((INITIAL - AMBIENT) / (solid - AMBIENT)) / rate
        preheated, cooled = fixed_contact(INITIAL, solid, tray, base=45.)
        solid_pass = abs(seconds - expected) <= 0.125 and seconds < preheated * STEP and BASE_INITIAL < cooled < 45.
        print(f"05-2 single particle on {substrate}: {'PASS' if solid_pass else 'FAIL'} "
              f"{INITIAL:g}→{solid:g} °C in {seconds:.3f} s, 45°C tray {preheated*STEP:.3f} s")
        passed &= solid_pass

    release_checks = (ASSETS / "WaxHeadReleaseChecks.cs").read_text(encoding="utf-8")
    interval = number(release_checks, "SweepSampleSteps")
    press_steps = np.ceil(SPACING / (np.array([5., 22., 50.]) * STEP))

    def wait_after_press(temperature, tray):
        remaining = freeze_steps(temperature, tray) - press_steps
        return np.ceil(remaining / interval) * interval * STEP

    for temperature in (melting, INITIAL, LIMIT):
        marble = wait_after_press(temperature, MARBLE)
        silicone = wait_after_press(temperature, SILICONE)
        faster = np.all((0 < marble) & (marble < silicone))
        passed &= faster
        print(f"05-3 single particle at {temperature:g} °C: {'PASS' if faster else 'FAIL'} "
              f"wait at 5/22/50 mm/s: marble {marble} s, silicone {silicone} s")
    return passed


def check_cooling_tail():
    start = COOLING_TAIL_TEMPERATURE
    speed = COOLING_TAIL_SPEED
    max_steps = int(np.ceil((start - AMBIENT) / (speed * STEP)))
    resources = (ASSETS / "WaxFluidSimulation.Resources.cs").read_text(encoding="utf-8")
    passed = (start == 55. and speed > 0. and AMBIENT == 25.
              and 'solver.SetFloat("_CoolingTailTemperature", WaxThermalModel.CoolingTailTemperature)' in resources
              and 'solver.SetFloat("_CoolingTailSpeed", WaxThermalModel.CoolingTailSpeed)' in resources
              and "thermal.x <= _CoolingTailTemperature && target < thermal.x" in SHADER
              and "max(_AmbientTemperature, min(temperature, thermal.x - _CoolingTailSpeed * _Step))" in SHADER)
    completion = []
    for scale in (1., PRESS_WINDOW_COOLING_SCALE):
        # Each coefficient can dominate the minimum cooling rate until the
        # exponential step becomes smaller than the unscaled linear step.
        t = np.full(3, start)
        rates = np.array([AIR, BULK, FRESH_AIR * AIR_FACTOR])
        decay = np.exp(-rates * (STEP * scale))
        expected = t.copy()
        first = np.zeros(3, dtype=int)
        expected_first = np.zeros(3, dtype=int)
        base = AMBIENT
        for step in range(1, max_steps + 2):
            previous = t.copy()
            t, base = thermal_exchange(t, base, rates, 0., scale=scale)
            ordinary = AMBIENT + (previous - AMBIENT) * decay
            expected_step = np.maximum(AMBIENT, np.minimum(ordinary, previous - speed * STEP))
            expected_ordinary = AMBIENT + (expected - AMBIENT) * decay
            expected = np.maximum(AMBIENT, np.minimum(expected_ordinary, expected - speed * STEP))
            passed &= (np.all(t >= AMBIENT) and np.all(t <= previous)
                       and np.allclose(t, expected_step, rtol=0, atol=1e-10)
                       and np.allclose(t, expected, rtol=0, atol=1e-10))
            first[(first == 0) & (t == AMBIENT)] = step
            expected_first[(expected_first == 0) & (expected == AMBIENT)] = step
        passed &= (np.all(first > 0) and np.array_equal(first, expected_first)
                   and np.all(t == AMBIENT))
        completion.append(", ".join(f"{actual * STEP:.3f} (expected {reference * STEP:.3f})"
                                    for actual, reference in zip(first, expected_first)))

    # A faster coefficient still wins, and net heating from a warm tray or spoon is unchanged.
    maximum = number(THERMAL, "MaximumCoolingRate")
    fast, _ = thermal_exchange(np.array([start]), AMBIENT, maximum, 0.)
    old_fast = AMBIENT + (start - AMBIENT) * np.exp(-maximum * STEP)
    t = np.array([40.])
    warmed, _ = thermal_exchange(t, 70., AIR, MARBLE)
    target = (AMBIENT * AIR + 70. * MARBLE) / (AIR + MARBLE)
    old_warm = target + (t - target) * np.exp(-(AIR + MARBLE) * STEP)
    spoon_warmed = spoon_exchange(t, LIMIT, 0., STEP)
    spoon_target = (AMBIENT * LEGACY_AIR + LIMIT * SPOON_EXCHANGE) / (LEGACY_AIR + SPOON_EXCHANGE)
    old_spoon_warm = spoon_target + (t - spoon_target) * np.exp(-(LEGACY_AIR + SPOON_EXCHANGE) * STEP)
    passed &= (old_fast < start - speed * STEP and np.allclose(fast, old_fast, rtol=0, atol=1e-10)
               and np.all(warmed > t) and np.allclose(warmed, old_warm, rtol=0, atol=1e-10)
               and np.all(spoon_warmed > t) and np.allclose(spoon_warmed, old_spoon_warm, rtol=0, atol=1e-10))
    print(f"202-1 cooling tail: {'PASS' if passed else 'FAIL'} {start:g}→{AMBIENT:g}°C at ≥{speed:g}°C/s, "
          f"air/bulk/fresh normal {completion[0]} s, hold {completion[1]} s, faster cooling and heating preserved")
    return passed


def check_above_cooling_tail():
    start = 60.
    end = COOLING_TAIL_TEMPERATURE
    passed = True
    times = []
    for scale in (1., PRESS_WINDOW_COOLING_SCALE):
        for rate in (AIR, BULK, AIR + MARBLE):
            expected_steps = int(np.ceil(np.log((start - AMBIENT) / (end - AMBIENT)) / (rate * STEP * scale)))
            t = np.array([start])
            base = AMBIENT
            first = None
            for step in range(1, expected_steps + 2):
                t, base = thermal_exchange(t, base, rate, 0., scale=scale)
                expected = AMBIENT + (start - AMBIENT) * np.exp(-rate * step * STEP * scale)
                passed &= np.allclose(t, expected, rtol=0, atol=1e-10)
                if t[0] <= end:
                    first = step
                    break
            passed &= first == expected_steps
            if rate == AIR:
                times.append(float('nan') if first is None else first * STEP)
    print(f"202-2 above cooling tail: {'PASS' if passed else 'FAIL'} {start:g}→{end:g}°C, "
          f"air normal/hold {times[0]:.3f}/{times[1]:.3f}s, both match the former exponential step and crossing time")
    return passed


def check_heat_transfer():
    # Asymmetric neighborhoods, solid/liquid temperatures, a spoon pair in
    # range of the poured group, and an isolated particle. No external baths.
    p = np.array([[0, 0, 0], [0.5, 0, 0], [-0.6, 0, 0], [0, 0.7, 0],
                  [0, 0, 0.6], [0, 0, 1.35], [4, 0, 0]])
    spoon = np.array([False, False, False, False, True, True, False])
    t = np.array([40., 95., 50., 70., 90., 30., 55.])
    links = thermal_links(p, spoon)
    passed = (np.allclose(links, links.T) and links.sum(axis=1).max() <= 1 + 1e-12
              and not links[spoon][:, ~spoon].any() and not links[-1].any())
    for conduction in (0., 0.5, 1.):
        result = conduct(t, links, conduction)
        passed &= (np.all(conduct(t * 0 + 80, links, conduction) == 80)
                   and np.isclose(result[4], 90 - conduction * STEP * (1 - 0.25)**3 * 60)
                   and np.all(result >= t.min()) and np.all(result <= t.max())
                   and all(abs(result[group].sum() - t[group].sum()) < 1e-10 for group in (spoon, ~spoon))
                   and (result[0] > t[0] if conduction else np.array_equal(result, t)))
    print(f"15 insulated conduction: {'PASS' if passed else 'FAIL'} symmetric, conserved, bounded, "
          "isothermal, isolated and separate spoon/poured groups at λ=0/0.5/1")
    # Reverse and forward transfer with conduction. Remove the analytic air
    # loss to isolate the wax + base budget (in particle heat capacity units).
    for start in (25., 70.):
        old = np.array([45., 52., 61.])
        p = np.array([[0., 0., 0.], [0.7, 0., 0.], [1.4, 0., 0.]])
        linked = thermal_links(p, np.zeros(3, dtype=bool))
        t = conduct(old, linked, 0.5)
        after, base = thermal_exchange(t, start, BULK, MARBLE, cooling=0.)
        target = (BULK * AMBIENT + MARBLE * start) / (BULK + MARBLE)
        mean = target + (t - target) * -expm1(-(BULK + MARBLE)*STEP) / ((BULK + MARBLE)*STEP)
        air_loss = BULK * STEP * (mean - AMBIENT).sum()
        expected = target + (t - target) * np.exp(-(BULK + MARBLE) * STEP)
        # The coldest particle can receive additional ambient cooling on the cold tray.
        tail_loss = 0.
        if start == AMBIENT:
            tail_loss = max(0., expected[0] - (t[0] - COOLING_TAIL_SPEED * STEP))
            expected[0] -= tail_loss
        residual = (after - old).sum() + BATCH * BASE_RATIO * (base - start) + air_loss + tail_loss
        conserved = (abs(residual) < len(t) / HEAT_SCALE and (base - start) * (old.mean() - start) > 0
                     and np.allclose(after, expected, rtol=0, atol=1e-10))
        passed &= conserved
        print(f"22 wax + tray balance: {'PASS' if conserved else 'FAIL'} {start:g}→{base:.7f}°C "
              f"residual={residual:.8f} particle·°C, tail loss={tail_loss:.8f}")
    # No contact on the next step: only the tray loses heat to the room.
    _, idle = thermal_exchange(np.array([80.]), 45., AIR, 0.)
    passed &= np.isclose(idle, AMBIENT + (45 - AMBIENT) * np.exp(-BASE_COOLING * STEP), atol=1e-10, rtol=0)
    # Follow one real crossing. Suppress tray contact to isolate the air term.
    probe = PourProbe(wax_parameters()["Runny"], 0.)
    x = -BOWL_RADIUS
    lip = probe.to_world(np.array([[x, spoon_floor(np.array([[x, 0.]]))[0], 0.]]))
    probe.append(lip, LIMIT, True, np.zeros_like(lip))
    probe.step()
    crossed = not probe.contained[0] and probe.remaining[0] == FRESH_SECONDS
    rates, expected = [], []
    slip_steps = round(FRESH_SECONDS / STEP)
    slip_ok = True
    for step in range(1, round(6.0 / STEP) + 1):
        before = probe.temperatures[0]
        expected.append(cooling_rates(before, probe.wax.melting, 1., 0., 0., True)[0])
        probe.step()
        slip_ok &= probe.remaining[0] > 0 if step < slip_steps else probe.remaining[0] == -FRESH_SECONDS
        rates.append(-np.log((probe.temperatures[0] - AMBIENT) / (before - AMBIENT)) / STEP)
    timed = (crossed and FRESH_SECONDS == 1.5 and slip_ok and np.allclose(rates, expected)
             and np.isclose(rates[0], 0.055) and rates[-1] < rates[0])
    for tray, fast, slow in ((MARBLE, 0.205, 0.0300), (SILICONE, 0.145, 0.0246)):
        timed &= np.isclose(sum(cooling_rates(95., 70., 1., tray, 1., True)), fast)
        timed &= np.isclose(sum(cooling_rates(65., 70., 1., tray, 1., True)), slow)
    print(f"15 timed cooling: {'PASS' if timed else 'FAIL'} {len(rates)} steps {rates[0]:.3f}→{rates[-1]:.3f}/s, "
          f"w={probe.remaining[0]:.2f}")
    for tray in (MARBLE, SILICONE):
        seconds = fixed_contact(85., 75., tray, melting=85.)[0] * STEP
        print(f"22 GlueGun, fully exposed 85→75°C on {tray:g}/s tray: {seconds:.3f}s")
        passed &= seconds > 1.
    return passed and timed


def check_reheat_boundary(wax):
    # Two stationary, exposed solids straddling the heater edge. Only the
    # illuminated particle uses the reheat rates. Do not tune production here.
    heat = number(THERMAL, "ReheatExchange")
    marble = number(THERMAL, "ReheatMarbleExchange")
    links = thermal_links(np.array([[0., 0., 0.], [SPACING, 0., 0.]]), np.array([False, False]))

    def sample(conduction, tray):
        external = np.array([AIR, LEGACY_AIR + heat])
        contact = np.array([MARBLE, tray])
        source = np.array([0., heat * (LIMIT - AMBIENT)])
        base = BASE_INITIAL
        t = np.full(2, AMBIENT)
        for _ in range(round(1 / STEP)):
            t = conduct(t, links, conduction)
            t, base = thermal_exchange(t, base, external, contact, source)
        return t

    passed = marble == 0.70
    for conduction in (0., 0.5, 1.):
        cold, lit = sample(conduction, marble)
        passed &= AMBIENT <= cold < lit <= LIMIT
        note = ""
        if lit < wax.melting:
            note = f", below remelt {wax.melting:g}°C, isolated 0.55/s trial lit={sample(conduction, 0.55)[1]:.2f}°C"
        print(f"15 GlueGun heater edge, 1 s, remelt={wax.melting:g}°C, λ={conduction:.1f}, marble={marble:.2f}/s "
              f"unlit/lit={cold:.2f}/{lit:.2f}°C{note}")
    return passed


@lru_cache(None)
def drop_balance(wax, hot, timed, conduction, tray):
    probe = PourProbe(wax, tray, timed, conduction)
    probe.emit(0., hot)
    landing = first = None
    for step in range(1, round(80 / STEP) + 1):
        probe.step()
        if landing is None and np.any(~probe.contained & (probe.positions[:, 1] <= RADIUS + 0.001)):
            landing = step
            mean = probe.temperatures.mean()
            coldest = probe.temperatures.min()
        if first is None and probe.solid.any():
            first = step
        if probe.solid.all():
            if landing is None or probe.contained.any():
                raise ValueError("Drop did not reach the tray")
            span = np.ptp(probe.positions[:, ::2], axis=0)
            return landing * STEP, mean, (first - landing) * STEP, (step - landing) * STEP, span, probe.base, coldest
    raise ValueError("Drop did not freeze within the 80 s observation limit")


def release_geometry(disk=False):
    # Stationary sensitivity case, not the deforming 05-3 GPU trial. Two layers
    # on the tray, five in the groove. Break ties by z, x, then lower layer.
    radius = number(FLUID, "StampRadius")
    width = number(FLUID, "DefaultGrooveWidth")
    columns = sorted((x*x + z*z, z, x) for z in range(-32, 33) for x in range(-32, 33))
    if disk:
        # Same six-layer footprint as ResetSolidificationTrial, sampled with no head.
        cells = [(x, y, z) for y in range(6) for _, z, x in columns[:(BATCH+5)//6]][:BATCH]
    else:
        cells = [(x, y, z) for r2, z, x in columns
                 for y in range(5 if r2 * SPACING**2 < radius**2 and abs(x * SPACING) < width/2 else 2)][:BATCH]
    index = {cell: i for i, cell in enumerate(cells)}
    # Precompute a sparse stencil. All nonzero neighbors are at most one cell away per axis.
    edges = [(i, j) for i, (x, y, z) in enumerate(cells)
             for dx, dy, dz in product(range(-1, 2), repeat=3)
             if (j := index.get((x+dx, y+dy, z+dz))) is not None and j != i]
    i, j = np.array(edges).T
    p = np.array(cells) * SPACING
    offset = p[i] - p[j]
    w = (1 - np.sum(offset**2, axis=1) / SUPPORT**2)**3
    sums = np.bincount(i, w)
    norm = np.maximum(1, sums)
    links = w / np.maximum(norm[i], norm[j])
    bias = np.array([np.bincount(i, w * axis) for axis in offset.T]) / (SPACING * norm)
    sparse = 1 - smoothstep(2.2, 3.15, sums)
    x, tray_gap, z = p.T
    inside = x*x + z*z < radius**2
    covered = x*x + z*z < (radius + RADIUS)**2
    recess = number(FLUID, "GrooveDepth") * (inside & (np.abs(x) < width/2))
    ceiling_gap = recess - 2 * RADIUS - tray_gap
    lowered = number(FLUID, "RimPressGap")
    contact = inside & (np.abs(lowered + ceiling_gap) < SPACING)

    def geometry(height):
        gap = np.where(covered, np.maximum(0, height + ceiling_gap), CONTACT)
        vertical = bias[1] * np.clip(np.where(bias[1] < 0, tray_gap, gap) / SPACING, 0, 1)
        lean = np.sqrt(bias[0]**2 + vertical**2 + bias[2]**2)
        exposure = np.maximum(sparse * np.clip(np.maximum(tray_gap, gap) / SPACING, 0, 1),
                              smoothstep(0.10, 0.30, lean))
        return exposure, np.clip(1 - gap / CONTACT, 0, 1)

    return geometry, tray_gap == 0, contact, i, j, links


class PressResult(NamedTuple):
    wait: float
    wax_at_press: float
    base_at_press: float
    base_at_release: float


def release_balance(setup, wax, hot, timed, conduction, substrate, base=BASE_INITIAL, ratio=BASE_RATIO):
    # Fixed pool as in 15, loaded all at once. Descend after one second and
    # measure the wait from full pressure, independently of the free drop.
    geometry, tray, contact, i, j, links = setup
    demo = (ASSETS / "WaxFluidDemo.cs").read_text(encoding="utf-8")
    start, speed = number(demo, "RaisedStampHeight"), number(demo, "DefaultPressSpeed")
    lowered = number(FLUID, "RimPressGap")
    press = round(1 / STEP)
    pressed = press + int(np.ceil((start - lowered) / (speed * STEP)))
    checks = (ASSETS / "WaxHeadReleaseChecks.cs").read_text(encoding="utf-8")
    interval = int(number(checks, "SweepSampleSteps"))
    threshold = number(FLUID, "DefaultHeadReleaseSolidFraction")
    t = np.full(len(tray), hot)
    exposure, head = geometry(start)
    solid = np.zeros(len(t), dtype=bool)
    poured = np.full(len(t), timed, dtype=bool)
    # Item 129b: 60/0.5 = 120 s; observe up to 120 s without changing the release rule.
    for step in range(1, pressed + round(120 / STEP) + 1):
        if conduction:
            t += conduction * STEP * np.bincount(i, links * (t[j] - t[i]))
        previous = exposure
        if press < step <= pressed:
            exposure, head = geometry(max(lowered, start - speed * (step - press) * STEP))
        air, bed = cooling_rates(t, wax.melting, previous, substrate, tray, poured & (head == 0))
        t, base = thermal_exchange(t, base, air + HEAD * head, bed, ratio=ratio)
        solid |= t <= wax.solid
        solid &= t < wax.melting
        poured &= ~solid
        if step == press:
            initial, after_pour = t.mean(), base
        if step >= pressed and (step - pressed) % interval == 0:
            if solid.all() or (solid.mean() >= threshold and contact.any() and solid[contact].all()):
                return PressResult((step - pressed) * STEP, initial, after_pour, base)
    raise ValueError("Release criterion not reached in 120 s")


class SealCoolingProfile(NamedTuple):
    first: float
    half: float
    full: float
    mean_plus5: float
    mean_solid: float
    base: float


def seal_cooling_profile(setup, wax, hot, substrate, ratio=BASE_RATIO, limit=120.):
    geometry, tray = setup[:2]
    exposure, _ = geometry(28.)
    t = np.full(len(tray), hot)
    base = BASE_INITIAL
    solid = t <= wax.solid
    first = half = mean_plus5 = mean_solid = None
    for step in range(1, round(limit / STEP) + 1):
        air, bed = cooling_rates(t, wax.melting, exposure, substrate, tray, ~solid)
        t, base = thermal_exchange(t, base, air, bed, ratio=ratio)
        solid |= t <= wax.solid
        time = step * STEP
        if first is None and solid.any():
            first = time
        if half is None and int(solid.sum()) * 2 >= len(t):
            half = time
        mean = float(t.mean())
        if mean_plus5 is None and mean <= wax.solid + 5.:
            mean_plus5 = time
        if mean_solid is None and mean <= wax.solid:
            mean_solid = time
        if solid.all():
            return SealCoolingProfile(first, half, time, mean_plus5, mean_solid, base)
    raise ValueError(f"Unpressed seal not solid within {limit:g} s")


def seal_cooling(setup, wax, hot, substrate, ratio=BASE_RATIO):
    profile = seal_cooling_profile(setup, wax, hot, substrate, ratio)
    return profile.first, profile.full, profile.base


def check_balance(waxes, hot):
    passed = check_heat_transfer()
    passed &= check_reheat_boundary(waxes["GlueGun"])
    setup = release_geometry()
    seal = release_geometry(disk=True)
    print(f"15/22 {hot:.4f} °C, tray {BASE_INITIAL:g} °C, capacity {BASE_RATIO:g} batches, "
          f"loss {BASE_COOLING:g}/s: 12-particle drop from landing, separate fixed {BATCH}-particle "
          f"press ({setup[2].sum()} in contact). Press begins after 1 s, wait from full pressure.")
    reference = {}
    for substrate, tray in (("marble", MARBLE), ("silicone", SILICONE)):
        # Retain the complete 15 comparison on marble; repeat the defaults on silicone.
        settings = product((0., 0.5, 1.), (False, True)) if tray == MARBLE else [(0., True)]
        for conduction, timed in settings:
            results = {}
            for name, wax in waxes.items():
                if wax not in results:  # GlitterTenacious shares all thermal and flow parameters.
                    drop = drop_balance(wax, hot, timed, conduction, tray)
                    press = release_balance(setup, wax, hot, timed, conduction, tray)
                    start = INITIAL if INITIAL >= wax.melting + 10 else hot
                    temperatures, _, duration = pour(wax, tray, 3., start, timed, conduction)
                    passed &= np.all(temperatures > wax.solid) and duration >= 0.1
                    results[wax] = drop, press, duration
                (landing, mean, first, full, span, base, _), press, duration = results[wax]
                passed &= (0 < first <= full < 80 and AMBIENT <= mean <= LIMIT and np.isfinite(span).all()
                           and BASE_INITIAL < base < press.base_at_press < LIMIT
                           and BASE_INITIAL < press.base_at_release < LIMIT and 0 < press.wait <= 120)
                if timed and not conduction:
                    if tray == MARBLE:
                        reference[name] = first
                    else:
                        passed &= reference[name] < first
                    if name == "Runny":
                        passed &= np.all(span < 18.)
                print(f"15 {substrate} {name} timed={int(timed)} λ={conduction:.1f} landing={landing:.3f}s/{mean:.2f}°C "
                      f"first={first:.3f}s full={full:.3f}s spanXZ={span[0]:.3f}/{span[1]:.3f}mm "
                      f"press={press.wax_at_press:.2f}°C wait={press.wait:.2f}s "
                      f"tray={BASE_INITIAL:g}→{press.base_at_press:.2f}→{press.base_at_release:.2f}°C "
                      f"contact3mm={duration:.3f}s")
        wax = waxes["Tenacious"]
        previous_first = np.inf
        for ratio in sorted({0.5, BASE_RATIO, 2.}):
            first, full, base = seal_cooling(seal, wax, hot, tray, ratio)
            # Item 129b: cooling rates scaled by 0.5; unpressed first freeze moves from 9-14 s to 15-21 s and full to <= 80 s.
            passed &= 15 <= first <= 21 and first < previous_first and first < full <= 80 and BASE_INITIAL < base < wax.solid
            previous_first = first
            print(f"22 {substrate} Tenacious unpressed {BATCH} particles, {seal[1].sum()*SPACING**2:.1f} mm², "
                  f"capacity {ratio:g}: first/full {first:.3f}/{full:.3f}s, tray at full freeze {base:.2f}°C")
        # Remove the previous seal at release and immediately load another, without resetting the tray.
        base = BASE_INITIAL
        for cycle in range(4):
            press = release_balance(setup, wax, hot, True, 0., tray, base)
            passed &= base < press.base_at_press < wax.solid and base < press.base_at_release < wax.solid
            print(f"22 {substrate} consecutive {cycle+1}: tray {base:.2f}→{press.base_at_press:.2f}→"
                  f"{press.base_at_release:.2f}°C, wait {press.wait:.2f}s")
            base = press.base_at_release
    # Item 129b: Tenacious marble timed first freeze moves from 9-11 s to 14-16 s.
    passed &= 14 <= reference["Tenacious"] <= 16
    print(f"15/22 CPU heat transfer and work time: {'PASS' if passed else 'FAIL'}")
    # 項目129: 実プレイに近い注ぎ温度（融点+10°C基準）での5,000粒子プールの冷却作業時間診断（計測のみ）。
    cache = {}
    for name, wax in waxes.items():
        if wax not in cache:
            cache[wax] = seal_cooling_profile(seal, wax, wax.melting + 10., MARBLE, BASE_RATIO, limit=120.)
        r = cache[wax]
        print(f"129 marble {name} pour={wax.melting + 10.:g}°C (melt+10, solid={wax.solid:g}°C) {BATCH} particles: "
              f"first={r.first:.3f}s half={r.half:.3f}s full={r.full:.3f}s "
              f"mean(solid+5/solid)={r.mean_plus5:.3f}/{r.mean_solid:.3f}s tray={BASE_INITIAL:g}→{r.base:.2f}°C; "
              f"tail ≤{COOLING_TAIL_TEMPERATURE:g}°C: ≥{COOLING_TAIL_SPEED:g}°C/s while cooling")
    return passed


def check_bubble_counts(traces):
    source = (ASSETS / "WaxFluidSimulation.Bubbles.cs").read_text(encoding="utf-8")
    beads = (ASSETS / "WaxBeadMelting.cs").read_text(encoding="utf-8")
    per_bead = number(beads, "ParticlesPerBead")
    particles = number(beads, "BeadsPerBatch") * per_bead
    mass = float(re.search(r"GramsPerBead = ([\d.]+)m;", beads)[1]) / per_bead / 0.001
    slots = number(source, "BubbleCapacity")
    factor = number(source, "ElectricFurnaceBubbleRateFactor")

    def rate(name):
        return float(re.search(rf"\b{name} = ([\d.]+)f \* RelativeParticleMass;", source)[1]) * mass

    stirring, pouring = rate("BubbleStirringRate"), rate("BubblePouringRate")
    # TryEmitBubble samples one host per empty slot. Estimate rim crossings with
    # all slots free, and stirring with the CPU model's mean influence × speed.
    def probability(expected):
        return -expm1(-expected * particles / slots)

    pour = slots * probability(pouring) * np.array([3000, 5000]) / particles
    born = slots * probability(stirring * 0.078 * 4)
    passed = (factor == 0.70 and 1 <= pour[0] <= pour[1] <= 3 and 0 < born <= 10)
    print(f"14 emission estimates: {'PASS' if passed else 'FAIL'} "
          f"3000/5000 crossings={pour.round(3)}, 4 s stirred={born:.3f}, electric factor={factor}")
    if traces is None:
        return passed

    # Candidate trajectories are independent of the rates. The trace contains
    # every successful pre-14 draw, including draws for already occupied slots.
    legacy = (0.12 * 0.30, 0.018 * 0.30)
    if particles != 5000 or slots != 256 or STEP != 1 / 120 or stirring > legacy[0] or pouring > legacy[1]:
        raise ValueError("Regenerate the bubble traces for this batch size, capacity or emission range")
    for seconds in (0, 4, 10):
        with (traces / f"{seconds}.csv").open(encoding="utf-8") as stream:
            rows = sorted(csv.DictReader(stream), key=lambda row: int(row["step"]))
        if {int(r["seed"]) for r in rows} != set(range(6202, 6210)):
            raise ValueError("Expected candidate records for seeds 6202–6209")
        for label, (mix, rim) in (("before", legacy), ("after", (stirring, pouring))):
            counts = np.zeros((8, 4), dtype=int)
            used = set()
            for row in rows:  # time order, first accepted draw wins even if the bubble later escaped
                seed, slot = int(row["seed"]), int(row["slot"])
                if int(row["seconds"]) != seconds or not 0 <= slot < slots:
                    raise ValueError("Unexpected bubble trial or slot")
                before = int(row["step"]) < round(seconds / STEP)
                expected = mix * float(row["agitation"]) * STEP if before else rim
                if (seed, slot) in used or float(row["random"]) >= probability(expected):
                    continue
                used.add((seed, slot))
                frozen = int(row["frozen"])
                surface = frozen and abs(float(row["y"]) - float(row["top"])) <= 0.75
                counts[seed - 6202] += (before, int(row["poured"]), frozen, surface)
            mean = counts.mean(axis=0)
            print(f"14 CPU {label} {seconds}s [born, poured, frozen, surface] seeds 6202–6209 "
                  f"{counts.tolist()} mean={mean}")
            passed &= bool(np.all(counts[:, 1] >= counts[:, 2]) and mean[1] > 0)
            if label == "after" and seconds == 4:
                passed &= bool(0 < mean[0] <= 10 and 0 < mean[3] <= 2)
    print(f"14 CPU bubble replay: {'PASS' if passed else 'FAIL'}")
    return passed


def check_bubble_gate_and_heater(waxes):
    # 項目82(B-3): 気泡発生ゲート（1/20・ヒーター1/30・電気炉×0.70の1回適用・入れ子分布）、
    # 定数一元化（BubbleCarveMaxRadius）、エンボスヒーターの気泡除去と過熱逆効果（再溶融・沸騰）のCPU確認。
    bubbles_cs = (ASSETS / "WaxFluidSimulation.Bubbles.cs").read_text(encoding="utf-8")
    density_compute = (ASSETS / "Resources" / "WaxDensityField.compute").read_text(encoding="utf-8")
    density_pass = (ASSETS / "WaxDensityFieldRenderer.DensityPass.cs").read_text(encoding="utf-8")

    mega_max = number(bubbles_cs, "BubbleMegaMaximumRadius")
    carve_linked = ("BubbleCarveMaxRadius = BubbleMegaMaximumRadius;" in bubbles_cs
                    and "float _BubbleCarveMaxRadius;" in density_compute
                    and "static const float BubbleCarveMaxRadius" not in density_compute
                    and "WaxFluidSimulation.BubbleCarveMaxRadius" in density_pass)
    furnace_factor = number(bubbles_cs, "ElectricFurnaceBubbleRateFactor")
    base_num, base_den = re.search(r"BubbleGateBaseChance = (\d+)f / (\d+)f;", bubbles_cs).groups()
    heater_num, heater_den = re.search(r"BubbleGateEmbossHeaterChance = (\d+)f / (\d+)f;", bubbles_cs).groups()
    base_chance = float(base_num) / float(base_den)
    heater_chance = float(heater_num) / float(heater_den)
    size_small = number(bubbles_cs, "BubbleSizeSmallChance")
    size_medium = number(bubbles_cs, "BubbleSizeMediumChance")
    few_small = number(bubbles_cs, "BubbleCountFewGivenSmall")
    mod_small = number(bubbles_cs, "BubbleCountModerateGivenSmall")
    few_med = number(bubbles_cs, "BubbleCountFewGivenMedium")
    mod_med = number(bubbles_cs, "BubbleCountModerateGivenMedium")
    few_large = number(bubbles_cs, "BubbleCountFewGivenLarge")
    mod_large = number(bubbles_cs, "BubbleCountModerateGivenLarge")

    # WaxBubbleGate.Hash と同一の 32-bit ハッシュで 20,000 固定シードを検証。
    seeds = np.arange(100000, 120000, dtype=np.uint32)

    def hash32(values):
        v = values.astype(np.uint32)
        v ^= v >> np.uint32(16)
        v = (v * np.uint32(0x7feb352d)) & np.uint32(0xffffffff)
        v ^= v >> np.uint32(15)
        v = (v * np.uint32(0x846ca68b)) & np.uint32(0xffffffff)
        return v ^ (v >> np.uint32(16))

    def rand_unit(salt):
        return (hash32(seeds ^ np.uint32(salt)) & np.uint32(0x00ffffff)) / 16777216.0

    u_gate = rand_unit(0x2c1b3c6d)
    u_size = rand_unit(0x297a2d39)
    u_count_tier = rand_unit(0x1b873593)

    p_candle = base_chance
    p_heater = heater_chance
    p_electric = base_chance * furnace_factor
    p_electric_heater = heater_chance * furnace_factor

    r_candle = float(np.mean(u_gate < p_candle))
    r_heater = float(np.mean(u_gate < p_heater))
    r_electric = float(np.mean(u_gate < p_electric))
    r_electric_heater = float(np.mean(u_gate < p_electric_heater))

    passed_mask = u_gate < p_candle
    is_small = passed_mask & (u_size < size_small)
    is_large = passed_mask & (u_size >= size_small + size_medium)
    small_few = int(np.sum(is_small & (u_count_tier < few_small)))
    large_many = int(np.sum(is_large & (u_count_tier >= few_large + mod_large)))

    # SetFurnace 内で粒子単位発生率に電気炉補正を二重適用していないことも確認。
    set_furnace_block = re.search(r"internal void SetFurnace\(WaxFurnace furnace\)\s*\{[^}]+\}", bubbles_cs)[0]
    no_double_electric = "ElectricFurnaceBubbleRateFactor" not in set_furnace_block

    gate_pass = (mega_max == 3.0 and carve_linked and no_double_electric
                 and np.isclose(base_chance, 1 / 20) and np.isclose(heater_chance, 1 / 30)
                 and np.isclose(p_electric / p_candle, 0.70) and np.isclose(p_electric_heater / p_heater, 0.70)
                 and abs(r_candle - p_candle) < 0.006 and abs(r_heater - p_heater) < 0.005
                 and abs(r_electric - p_electric) < 0.005 and abs(r_electric_heater - p_electric_heater) < 0.005
                 and small_few > large_many * 10 and (large_many / len(seeds)) < 0.002)
    print(f"82 bubble gate distribution: {'PASS' if gate_pass else 'FAIL'} "
          f"base={r_candle:.5f} heater={r_heater:.5f} electric={r_electric:.5f} "
          f"electric+heater={r_electric_heater:.5f} smallFew={small_few} largeMany={large_many} "
          f"carveLinked={carve_linked} singleElectric={no_double_electric}")

    # エンボスヒーターのフチ加熱・表面気泡除去・過熱逆効果（再溶融＋沸騰気泡）。
    heater_exchange = number(bubbles_cs, "EmbossHeaterExchange")
    overheat_temp = number(bubbles_cs, "EmbossHeaterOverheatTemperature")
    remove_seconds = number(bubbles_cs, "EmbossHeaterRemoveSeconds")
    boil_rate = float(re.search(r"EmbossHeaterBoilBubbleRate = ([\d.]+)f \* RelativeParticleMass;", bubbles_cs)[1]) * 0.30
    wax = waxes["Tenacious"]

    def rim_step(temp, tray_contact):
        rate = LEGACY_AIR + heater_exchange + MARBLE * tray_contact
        target = (AMBIENT * LEGACY_AIR + LIMIT * heater_exchange + BASE_INITIAL * MARBLE * tray_contact) / rate
        after = min(LIMIT, target + (temp - target) * np.exp(-rate * STEP))
        return float(cooling_tail(temp, target, after, STEP))

    # 1) 短時間照射 (0.20s): フチ表面の配置気泡が除去され、温度が上昇する（まだ再溶融前）。
    t_surface = 45.0
    bubble_phase = 2
    exposure = 0.0
    for _ in range(round(0.20 / STEP)):
        t_surface = rim_step(t_surface, tray_contact=0.0)
        if bubble_phase in (1, 2):
            exposure += STEP
            if exposure >= remove_seconds:
                bubble_phase = 4
    removal_pass = (bubble_phase == 4 and 45.0 < t_surface < wax.melting)
    print(f"82 emboss heater removal: {'PASS' if removal_pass else 'FAIL'} "
          f"phase=2→{bubble_phase} after 0.20 s (threshold {remove_seconds:g} s), "
          f"rim T=45.00→{t_surface:.2f}°C (< melt {wax.melting:g}°C)")

    # 2) 過熱 (2.50s): 固化フチが再溶融 (T >= melt) し、90℃超の過熱域で沸騰気泡が発生（T <= 100℃）。
    t_top = 50.0
    t_bottom = 50.0
    solid_top = True
    boil_expected = 0.0
    for _ in range(round(2.50 / STEP)):
        t_top = rim_step(t_top, tray_contact=0.0)
        t_bottom = rim_step(t_bottom, tray_contact=1.0)
        if t_top >= wax.melting:
            solid_top = False
        if not solid_top and t_top >= overheat_temp:
            superheat = np.clip((t_top - overheat_temp) / max(1.0, LIMIT - overheat_temp), 0.0, 1.0)
            boil_expected += boil_rate * (0.25 + 0.75 * superheat) * STEP * 27
    overheat_pass = (not solid_top and overheat_temp <= t_bottom <= t_top <= LIMIT and boil_expected > 0.5)
    print(f"82 emboss heater overheat: {'PASS' if overheat_pass else 'FAIL'} "
          f"2.50 s rim T bottom/top={t_bottom:.2f}/{t_top:.2f}°C (overheat≥{overheat_temp:g}°C, limit≤{LIMIT:g}°C), "
          f"remelted={not solid_top}, expected boil bubbles (27 rim particles)={boil_expected:.2f}")
    return gate_pass and removal_pass and overheat_pass


def check_spoon_wall_adhesion(wax, hot):
    # 項目81(B-2): WaxFluid.compute の壁面付着式（壁接触層・薄膜条件・粘度/材質依存）の CPU 確認。
    def adhesion_strength(coeff, temperature, wall_gap, above_weight):
        mu = float(wax.viscosity(temperature))
        wall_contact = 1.0 - float(smoothstep(0.0, SPACING, wall_gap))
        thin_film = 1.0 - float(smoothstep(0.6, 2.6, above_weight))
        return coeff * mu * wall_contact * thin_film

    cool = (75.0 * SPOON_EXCHANGE + AMBIENT * LEGACY_AIR) / (SPOON_EXCHANGE + LEGACY_AIR)
    hot_normal = adhesion_strength(NORMAL_SPOON_ADHESION, hot, 0.0, 0.0)
    hot_fluorine = adhesion_strength(FLUORINE_SPOON_ADHESION, hot, 0.0, 0.0)
    cool_normal = adhesion_strength(NORMAL_SPOON_ADHESION, cool, 0.0, 0.0)
    away_wall = adhesion_strength(NORMAL_SPOON_ADHESION, hot, SPACING, 0.0)
    under_column = adhesion_strength(NORMAL_SPOON_ADHESION, hot, 0.0, 2.6)
    # 75°傾斜のスプーン中心で静止摩擦が接線重力 sin(75°) を上回ることを確認。
    sin_tilt = sin(TILT)
    passed = (NORMAL_SPOON_ADHESION > 0.0 and FLUORINE_SPOON_ADHESION == 0.0
              and hot_normal > sin_tilt and hot_fluorine == 0.0
              and cool_normal > hot_normal and away_wall == 0.0 and under_column == 0.0)
    print(f"10-2 spoon wall adhesion: {'PASS' if passed else 'FAIL'} "
          f"normal={NORMAL_SPOON_ADHESION:g}, fluorine={FLUORINE_SPOON_ADHESION:g}, "
          f"yield/g hot={hot_normal:.2f}, cool={cool_normal:.2f}, fluorine={hot_fluorine:.2f}, "
          f"away={away_wall:.2f}, column={under_column:.2f} (sin75°={sin_tilt:.3f})")
    return passed


def check_wetting_phase_split(waxes, hot):
    # 項目167: 濡れ広がりの段階分割（注ぎ完了後から押印窓まで 0.18、押印窓以降 0.06）の定数配線と
    # Runny 自由落下スパン gate (< 18 mm) の確認。
    wired = (WETTING_SPREAD == 0.06
             and PRE_PRESS_WETTING_SPREAD == 0.18
             and "PrePressWettingSpread" in FLUID
             and "pressWindowOpened" in FLUID
             and "ResetWettingPhaseState" in FLUID)
    runny = waxes["Runny"]

    def run_split(tray, mode):
        initial_spread = PRE_PRESS_WETTING_SPREAD if mode == "from_pour" else WETTING_SPREAD
        probe = PourProbe(runny, tray, timed=True, conduction=0., wetting_spread=initial_spread)
        probe.emit(0., hot)
        boost_start = 0.0 if mode == "from_pour" else None
        press_return = None
        for step in range(1, round(80 / STEP) + 1):
            if mode in ("post_pour", "post_pour_then_press") and press_return is None:
                if boost_start is None and not probe.contained.any() and np.all(probe.remaining <= 0):
                    boost_start = (step - 1) * STEP
                    probe.wetting_spread = PRE_PRESS_WETTING_SPREAD
                elif mode == "post_pour_then_press" and boost_start is not None:
                    if (step - 1) * STEP - boost_start >= 1.0:
                        press_return = (step - 1) * STEP
                        probe.wetting_spread = WETTING_SPREAD
            probe.step()
            if probe.solid.all():
                span = np.ptp(probe.positions[:, ::2], axis=0)
                return span, boost_start, press_return, probe.wetting_spread
        raise ValueError(f"Wetting phase split drop ({mode}) did not freeze within 80 s")

    passed = wired
    for substrate, tray in (("marble", MARBLE), ("silicone", SILICONE)):
        span_pour, start_pour, _, final_pour = run_split(tray, "from_pour")
        rejected_ok = bool(np.any(span_pour >= 18.))
        passed &= rejected_ok
        print(f"167 wetting phase split {substrate} from_pour (rejected): {'PASS' if rejected_ok else 'FAIL'} "
              f"boost={start_pour:.3f}s→∞ finalSpread={final_pour:.2f} spanXZ={span_pour[0]:.3f}/{span_pour[1]:.3f}mm (expect >=18mm)")

        span_post, start_post, _, final_post = run_split(tray, "post_pour")
        post_ok = bool(np.all(span_post < 18.) and final_post == PRE_PRESS_WETTING_SPREAD)
        passed &= post_ok
        print(f"167 wetting phase split {substrate} post_pour (adopted): {'PASS' if post_ok else 'FAIL'} "
              f"boost={start_post:.3f}s→∞ finalSpread={final_post:.2f} spanXZ={span_post[0]:.3f}/{span_post[1]:.3f}mm (<18mm gate)")

        span_press, start_press, ret_press, final_press = run_split(tray, "post_pour_then_press")
        press_ok = bool(np.all(span_press < 18.) and ret_press is not None and final_press == WETTING_SPREAD)
        passed &= press_ok
        print(f"167 wetting phase split {substrate} post_pour_then_press: {'PASS' if press_ok else 'FAIL'} "
              f"boost={start_press:.3f}s→{ret_press:.3f}s finalSpread={final_press:.2f} spanXZ={span_press[0]:.3f}/{span_press[1]:.3f}mm (<18mm gate)")
    print(f"167 wetting phase split CPU check: {'PASS' if passed else 'FAIL'} (wired={wired})")
    return passed


def check_stirrer_grip_saturation():
    # 項目173／177／179: 攪拌道具別の1ステップ変位飽和（既定 棒 1.0x / へら 2.0x spacing、GUIスライダー 0.0〜3.0 / 0.05刻み）と、161系手動計測の早期終了配線。
    resources_cs = (ASSETS / "WaxFluidSimulation.Resources.cs").read_text(encoding="utf-8")
    demo_cs = (ASSETS / "WaxFluidDemo.cs").read_text(encoding="utf-8")
    controls_cs = (ASSETS / "WaxFluidDemo.Controls.cs").read_text(encoding="utf-8")
    perf_cs = (ASSETS / "WaxCentreFlowPerfChecks.cs").read_text(encoding="utf-8")

    min_grip = number(FLUID, "MinStirrerGripScale")
    max_grip = number(FLUID, "MaxStirrerGripScale")
    step_grip = number(FLUID, "StirrerGripScaleStep")
    max_manual_speed = number(demo_cs, "MaxManualStirSpeedMmPerSecond")
    early_stop_after = int(number(perf_cs, "RunawayEarlyStopAfterSeconds"))
    set_shape_match = re.search(r"void SetStirrerShape\(WaxStirrerShape shape\)\s*\{([^}]*)\}", FLUID)
    set_grip_match = re.search(r"void SetStirrerGripScales\(float rodGripScale, float spatulaGripScale\)\s*\{([^}]*)\}", FLUID)
    wired = (
        STIRRER_MAX_STEP_DISPLACEMENT_SPACING == 1.0
        and SPATULA_MAX_STEP_DISPLACEMENT_SPACING == 1.5
        and SPATULA_MAX_STEP_DISPLACEMENT_SPACING > STIRRER_MAX_STEP_DISPLACEMENT_SPACING
        and min_grip == 0.0
        and max_grip == 3.0
        and step_grip == 0.05
        and 'Shader.PropertyToID("_StirrerMaxStepDisplacement")' in FLUID
        and "internal float RodGripScale { get; private set; } = StirrerMaxStepDisplacementSpacing;" in FLUID
        and "internal float SpatulaGripScale { get; private set; } = SpatulaMaxStepDisplacementSpacing;" in FLUID
        and "ActiveStirrerMaxStepDisplacementSpacing => StirrerShape == WaxStirrerShape.Spatula" in FLUID
        and "? SpatulaGripScale : RodGripScale;" in FLUID
        and "ActiveStirrerMaxStepDisplacement => ActiveStirrerMaxStepDisplacementSpacing * ParticleSpacing;" in FLUID
        and set_shape_match is not None
        and "solver.SetFloat(ShaderId.StirrerMaxStepDisplacement, ActiveStirrerMaxStepDisplacement);" in set_shape_match[1]
        and set_grip_match is not None
        and "Mathf.Clamp(rodGripScale, MinStirrerGripScale, MaxStirrerGripScale)" in set_grip_match[1]
        and "Mathf.Clamp(spatulaGripScale, MinStirrerGripScale, MaxStirrerGripScale)" in set_grip_match[1]
        and "solver.SetFloat(ShaderId.StirrerMaxStepDisplacement, ActiveStirrerMaxStepDisplacement);" in set_grip_match[1]
        and "SetStirrerGripScales" not in perf_cs
        and "SetStirrerShape(StirrerShape);" in resources_cs
        and "_StirrerMaxStepDisplacement" not in resources_cs
        and "float _StirrerMaxStepDisplacement;" in SHADER
        and "_StirrerMaxStepDisplacement / _Step" in SHADER
        and max_manual_speed == 240.0
        and early_stop_after == 5
        and "StirMode.ManualThrash" in perf_cs
        and "EarlyStopped" in perf_cs
    )
    gui_wired = (
        "rodGripScaleText" in controls_cs
        and "spatulaGripScaleText" in controls_cs
        and "DrawTuningSlider(rodGripScaleText.Get(fluid.RodGripScale" in controls_cs
        and "DrawTuningSlider(spatulaGripScaleText.Get(fluid.SpatulaGripScale" in controls_cs
        and controls_cs.count("WaxFluidSimulation.MinStirrerGripScale, WaxFluidSimulation.MaxStirrerGripScale") >= 2
        and "WaxFluidSimulation.StirrerGripScaleStep" in controls_cs
        and "SnapStirrerGripScale(" in controls_cs
        and "fluid.SetStirrerGripScales(rodGripScale, spatulaGripScale);" in controls_cs
    )

    def grip_step_unsat(velocity, stirrer_velocity, drag, influence):
        blend = float(np.clip(drag * STEP * influence, 0.0, 1.0))
        return velocity + (stirrer_velocity - velocity) * blend

    def grip_step_sat(velocity, stirrer_velocity, drag, influence, spacing, limit_spacing):
        if influence <= 0.0:
            return velocity.copy()
        max_disp = limit_spacing * spacing
        max_speed = max_disp / STEP
        stir_norm = float(np.linalg.norm(stirrer_velocity))
        if stir_norm > max_speed and stir_norm > 0.0:
            grip_velocity = stirrer_velocity * (max_speed / stir_norm)
        else:
            grip_velocity = stirrer_velocity
        blend = float(np.clip(drag * STEP * influence, 0.0, 1.0))
        target = velocity + (grip_velocity - velocity) * blend
        delta = target - velocity
        delta_norm = float(np.linalg.norm(delta))
        if delta_norm > max_speed and delta_norm > 0.0:
            delta = delta * (max_speed / delta_norm)
        return velocity + delta

    def vec_x(speed):
        return np.array([speed, 0.0, 0.0], dtype=float)

    passed = wired
    visc_damping = float(0.78 ** (0.387 / 0.42))
    auto_speed = 2.25 * 8.0
    max_observed = {}
    for label, spacing in (("Fine", 0.50), ("Standard", SPACING)):
        shape_peaks = {}
        one_step_240 = {}
        for shape, drag, limit_spacing in (
            ("Rod", ROD_STIRRER_DRAG, STIRRER_MAX_STEP_DISPLACEMENT_SPACING),
            ("Spatula", SPATULA_STIRRER_DRAG, SPATULA_MAX_STEP_DISPLACEMENT_SPACING),
        ):
            max_disp = limit_spacing * spacing
            max_speed = max_disp / STEP
            # 1ステップ変位が NeighborSupport (2 * spacing) を超えないこと（CFL <= 1セル）
            passed &= max_disp <= 2.0 * spacing + 1e-12
            peak_disp = 0.0
            # 静止（0 mm/s）: 非飽和式と一致し減速（非貫通維持）
            v_init = vec_x(20.0)
            v_unsat = grip_step_unsat(v_init, vec_x(0.0), drag, 1.0)
            v_sat = grip_step_sat(v_init, vec_x(0.0), drag, 1.0, spacing, limit_spacing)
            passed &= bool(np.allclose(v_sat, v_unsat, atol=1e-12, rtol=0.0))
            if shape == "Spatula":
                passed &= bool(np.linalg.norm(v_sat) == 0.0)

            # 自動攪拌（18 mm/s）と通常手動攪拌（45 mm/s）: 非飽和式と完全一致
            for speed in (auto_speed, 45.0):
                for inf in (0.25, 0.5, 1.0):
                    v0 = vec_x(0.0)
                    vu = grip_step_unsat(v0, vec_x(speed), drag, inf)
                    vs = grip_step_sat(v0, vec_x(speed), drag, inf, spacing, limit_spacing)
                    passed &= bool(np.allclose(vs, vu, atol=1e-12, rtol=0.0))

            # 高速押し込み（120 / 180 / 240 mm/s）: 1ステップと60ステップ連続押し込みで道具別上限以下
            for speed in (120.0, 180.0, 240.0):
                v_one = grip_step_sat(vec_x(0.0), vec_x(speed), drag, 1.0, spacing, limit_spacing)
                disp_one = float(np.linalg.norm(v_one)) * STEP
                peak_disp = max(peak_disp, disp_one)
                passed &= disp_one <= max_disp + 1e-12
                if speed == 240.0:
                    one_step_240[shape] = disp_one

                v_cont = vec_x(0.0)
                for _ in range(60):
                    v_cont = grip_step_sat(v_cont, vec_x(speed), drag, 1.0, spacing, limit_spacing)
                    disp_cont = float(np.linalg.norm(v_cont)) * STEP
                    peak_disp = max(peak_disp, disp_cont)
                    passed &= disp_cont <= max_disp + 1e-12
                    v_cont = v_cont * visc_damping

            # 180°急反転（-max_speed -> +240 mm/s）
            v_prev = vec_x(-max_speed)
            v_rev = grip_step_sat(v_prev, vec_x(240.0), drag, 1.0, spacing, limit_spacing)
            delta_disp = float(np.linalg.norm(v_rev - v_prev)) * STEP
            after_disp = float(np.linalg.norm(v_rev)) * STEP
            peak_disp = max(peak_disp, delta_disp, after_disp)
            passed &= delta_disp <= max_disp + 1e-12 and after_disp <= max_disp + 1e-12
            shape_peaks[shape] = peak_disp

        # 飽和上限ピークはへらが棒の2倍、240 mm/s・influence=1.0 の1ステップ目変位もへらが棒より大きい
        # （棒は drag=80/s で blend=2/3 のため上限の 2/3、へらは drag=160/s で blend=1.0 のため上限そのもの → 比 3.0）。
        rod_blend = float(np.clip(ROD_STIRRER_DRAG * STEP, 0.0, 1.0))
        spatula_blend = float(np.clip(SPATULA_STIRRER_DRAG * STEP, 0.0, 1.0))
        expected_one_step_ratio = (
            (SPATULA_MAX_STEP_DISPLACEMENT_SPACING / STIRRER_MAX_STEP_DISPLACEMENT_SPACING)
            * (spatula_blend / rod_blend)
        )
        passed &= (
            shape_peaks["Spatula"] > shape_peaks["Rod"]
            and bool(np.isclose(shape_peaks["Spatula"], (SPATULA_MAX_STEP_DISPLACEMENT_SPACING / STIRRER_MAX_STEP_DISPLACEMENT_SPACING) * shape_peaks["Rod"], atol=1e-12, rtol=0.0))
            and one_step_240["Spatula"] > one_step_240["Rod"]
            and bool(np.isclose(one_step_240["Spatula"], expected_one_step_ratio * one_step_240["Rod"], atol=1e-12, rtol=0.0))
        )
        max_observed[label] = shape_peaks

    # 項目179: スライダー境界（0.0 / 3.0）と 0.05 刻みスナップのCPU確認
    bounds_ok = True
    for label, spacing in (("Fine", 0.50), ("Standard", SPACING)):
        for shape, drag in (("Rod", ROD_STIRRER_DRAG), ("Spatula", SPATULA_STIRRER_DRAG)):
            # limit_spacing = 0.0: 240 mm/s 押し込み・静止減速ともに速度変化ゼロかつ有限値
            v_push0 = grip_step_sat(vec_x(0.0), vec_x(240.0), drag, 1.0, spacing, 0.0)
            v_stop0 = grip_step_sat(vec_x(20.0), vec_x(0.0), drag, 1.0, spacing, 0.0)
            bounds_ok &= (
                bool(np.all(np.isfinite(v_push0)))
                and bool(np.all(np.isfinite(v_stop0)))
                and bool(np.allclose(v_push0, vec_x(0.0), atol=1e-12, rtol=0.0))
                and bool(np.allclose(v_stop0, vec_x(20.0), atol=1e-12, rtol=0.0))
            )

            # limit_spacing = 3.0: 1ステップと60ステップ連続押し込み変位が 3.0 * spacing 以下
            max_disp3 = max_grip * spacing
            v_one3 = grip_step_sat(vec_x(0.0), vec_x(240.0), drag, 1.0, spacing, max_grip)
            disp_one3 = float(np.linalg.norm(v_one3)) * STEP
            bounds_ok &= disp_one3 <= max_disp3 + 1e-12
            v_cont3 = vec_x(0.0)
            for _ in range(60):
                v_cont3 = grip_step_sat(v_cont3, vec_x(240.0), drag, 1.0, spacing, max_grip)
                disp_cont3 = float(np.linalg.norm(v_cont3)) * STEP
                bounds_ok &= disp_cont3 <= max_disp3 + 1e-12
                v_cont3 = v_cont3 * visc_damping
            if label == "Fine" and shape == "Spatula":
                fine_spat_def = SPATULA_MAX_STEP_DISPLACEMENT_SPACING * 0.50
                bounds_ok &= (
                    disp_one3 > fine_spat_def
                    and bool(np.isclose(disp_one3, max_disp3, atol=1e-12, rtol=0.0))
                )

    inv_grip_step = np.float32(round(1.0 / step_grip))
    snap_ok = True
    for i in range(61):
        v = np.float32(i) / inv_grip_step
        snapped = np.float32(np.clip(np.round(v * inv_grip_step) / inv_grip_step, np.float32(min_grip), np.float32(max_grip)))
        snap_ok &= bool(snapped == v)

    passed &= gui_wired and bounds_ok and snap_ok
    fine_rod_lim = STIRRER_MAX_STEP_DISPLACEMENT_SPACING * 0.50
    fine_spat_lim = SPATULA_MAX_STEP_DISPLACEMENT_SPACING * 0.50
    std_rod_lim = STIRRER_MAX_STEP_DISPLACEMENT_SPACING * SPACING
    std_spat_lim = SPATULA_MAX_STEP_DISPLACEMENT_SPACING * SPACING
    print(
        f"173/177/179 stirrer grip saturation: {'PASS' if passed else 'FAIL'} "
        f"limits(Rod={STIRRER_MAX_STEP_DISPLACEMENT_SPACING:g}x, Spatula={SPATULA_MAX_STEP_DISPLACEMENT_SPACING:g}x spacing, range={min_grip:g}..{max_grip:g} step={step_grip:g}) "
        f"(Fine Rod max={max_observed['Fine']['Rod']:.4f}/{fine_rod_lim:.4f}mm, "
        f"Spatula max={max_observed['Fine']['Spatula']:.4f}/{fine_spat_lim:.4f}mm; "
        f"Standard Rod max={max_observed['Standard']['Rod']:.4f}/{std_rod_lim:.4f}mm, "
        f"Spatula max={max_observed['Standard']['Spatula']:.4f}/{std_spat_lim:.4f}mm), "
        f"maxManualSpeed={max_manual_speed:g}mm/s, earlyStop={early_stop_after}s, "
        f"wired={wired}, gui={gui_wired}, bounds={bounds_ok}, snap={snap_ok}"
    )
    return passed


def check_stirrer_grip_density_fade():
    # 項目181: 掴みの密度フェード（局所近傍数による掴み上限の滑らかな減衰・下限維持・上限/スライダーとの合成・新規UAVなし）。
    resources_cs = (ASSETS / "WaxFluidSimulation.Resources.cs").read_text(encoding="utf-8")
    perf_cs = (ASSETS / "WaxCentreFlowPerfChecks.cs").read_text(encoding="utf-8")

    runaway_neighbor_threshold = int(number(perf_cs, "RunawayNeighborThreshold"))
    start_n = STIRRER_GRIP_FADE_START_NEIGHBORS
    end_n = STIRRER_GRIP_FADE_END_NEIGHBORS
    floor_val = STIRRER_GRIP_FADE_FLOOR
    constants_ok = (
        start_n == 150
        and start_n > 114
        and end_n == 230
        and end_n > start_n
        and floor_val == 0.25
        and 0.0 < floor_val < 1.0
    )

    predict_bind_match = re.search(r"predict = Bind\((.*?)\);", resources_cs, re.DOTALL)
    predict_uav_count = len(re.findall(r'\("_', predict_bind_match[1])) if predict_bind_match else -1

    resources_wired = (
        'solver.SetInt("_StirrerGripFadeStartNeighbors", StirrerGripFadeStartNeighbors);' in resources_cs
        and 'solver.SetInt("_StirrerGripFadeEndNeighbors", StirrerGripFadeEndNeighbors);' in resources_cs
        and 'solver.SetFloat("_StirrerGripFadeFloor", StirrerGripFadeFloor);' in resources_cs
        and predict_uav_count == 5
        and 'solver.SetBuffer(predict, "_PredictCellHeads", cellHeads);' in resources_cs
        and 'solver.SetBuffer(predict, "_PredictNext", next);' in resources_cs
    )

    fade_fn_match = re.search(r"float StirrerGripDensityFade\b.*?\n\}", SHADER, re.DOTALL)
    fade_fn_body = fade_fn_match[0] if fade_fn_match else ""
    predict_match = re.search(r"void Predict\b.*?\n\}", SHADER, re.DOTALL)
    predict_body = predict_match[0] if predict_match else ""

    shader_wired = (
        "StructuredBuffer<int> _PredictCellHeads;" in SHADER
        and "StructuredBuffer<int> _PredictNext;" in SHADER
        and "int _StirrerGripFadeStartNeighbors;" in SHADER
        and "int _StirrerGripFadeEndNeighbors;" in SHADER
        and "float _StirrerGripFadeFloor;" in SHADER
        and "_SupportGridValid == 0" in fade_fn_body
        and "_PredictCellHeads[" in fade_fn_body
        and "_PredictNext[" in fade_fn_body
        and "neighborCount >= _StirrerGripFadeEndNeighbors" in fade_fn_body
        and "return _StirrerGripFadeFloor;" in fade_fn_body
        and "smoothstep((float)_StirrerGripFadeStartNeighbors, (float)_StirrerGripFadeEndNeighbors, (float)neighborCount)" in fade_fn_body
        and "lerp(1.0, _StirrerGripFadeFloor, t)" in fade_fn_body
        and "float densityFade = StirrerGripDensityFade(id, previous.xyz);" in predict_body
        and "float maxGripSpeed = (_StirrerMaxStepDisplacement / _Step) * densityFade;" in predict_body
    )

    def density_fade(neighbor_count):
        if neighbor_count <= start_n:
            return 1.0
        if neighbor_count >= end_n:
            return floor_val
        t = (neighbor_count - start_n) / (end_n - start_n)
        s = t * t * (3.0 - 2.0 * t)
        return 1.0 + (floor_val - 1.0) * s

    def grip_step_faded(velocity, stirrer_velocity, drag, influence, spacing, limit_spacing, neighbor_count):
        if influence <= 0.0:
            return velocity.copy()
        fade = density_fade(neighbor_count)
        max_disp = limit_spacing * spacing * fade
        max_speed = max_disp / STEP
        stir_norm = float(np.linalg.norm(stirrer_velocity))
        if stir_norm > max_speed and stir_norm > 0.0:
            grip_velocity = stirrer_velocity * (max_speed / stir_norm)
        else:
            grip_velocity = stirrer_velocity
        blend = float(np.clip(drag * STEP * influence, 0.0, 1.0))
        target = velocity + (grip_velocity - velocity) * blend
        delta = target - velocity
        delta_norm = float(np.linalg.norm(delta))
        if delta_norm > max_speed and delta_norm > 0.0:
            delta = delta * (max_speed / delta_norm)
        return velocity + delta

    def vec_x(speed):
        return np.array([speed, 0.0, 0.0], dtype=float)

    # 1) 通常密度では厳密に 1.0、項目173/177/179の式とビット一致
    normal_ok = all(density_fade(n) == 1.0 for n in range(0, start_n + 1))
    auto_speed = 2.25 * 8.0
    for label, spacing in (("Fine", 0.50), ("Standard", SPACING)):
        for drag, limit_spacing in (
            (ROD_STIRRER_DRAG, STIRRER_MAX_STEP_DISPLACEMENT_SPACING),
            (SPATULA_STIRRER_DRAG, SPATULA_MAX_STEP_DISPLACEMENT_SPACING),
        ):
            for n in (0, 26, 34, 42, 114, start_n):
                for speed in (0.0, auto_speed, 45.0, 120.0, 180.0, 240.0):
                    v0 = vec_x(20.0) if speed == 0.0 else vec_x(0.0)
                    v_base = grip_step_faded(v0, vec_x(speed), drag, 1.0, spacing, limit_spacing, 0)
                    v_cur = grip_step_faded(v0, vec_x(speed), drag, 1.0, spacing, limit_spacing, n)
                    normal_ok &= bool(np.array_equal(v_cur, v_base))

    # 2) 単調非増加（start..end で狭義単調減少）かつ 161c 暴走基準 (200) で Fine へら上限が 60mm/s 未満
    fades = [density_fade(n) for n in range(0, 401)]
    monotone_ok = (
        all(fades[n + 1] <= fades[n] for n in range(0, 400))
        and all(fades[n + 1] < fades[n] for n in range(start_n, end_n))
        and all(np.isfinite(f) and floor_val <= f <= 1.0 for f in fades)
    )
    fade_at_runaway = density_fade(runaway_neighbor_threshold)
    fine_spatula_speed_at_runaway = (SPATULA_MAX_STEP_DISPLACEMENT_SPACING * 0.50 * fade_at_runaway) / STEP
    rod_safe_speed = (STIRRER_MAX_STEP_DISPLACEMENT_SPACING * 0.50) / STEP
    runaway_ok = fade_at_runaway < 0.50 and fine_spatula_speed_at_runaway < rod_safe_speed

    # 3) 下限張り付き
    floor_ok = all(
        np.isfinite(density_fade(n)) and density_fade(n) == floor_val
        for n in (end_n, end_n + 1, 300, 1000, 7578)
    )

    # 4) 道具別上限（棒 1.0 / へら 1.5、項目208で 2.0 から変更）および項目179スライダー（0.0〜3.0）との合成
    visc_damping = float(0.78 ** (0.387 / 0.42))
    compose_ok = True
    for label, spacing in (("Fine", 0.50), ("Standard", SPACING)):
        for drag in (ROD_STIRRER_DRAG, SPATULA_STIRRER_DRAG):
            for slider in (0.0, 0.5, STIRRER_MAX_STEP_DISPLACEMENT_SPACING, SPATULA_MAX_STEP_DISPLACEMENT_SPACING, 3.0):
                for n in (40, 114, start_n, 190, runaway_neighbor_threshold, end_n, 500):
                    expected_max_disp = slider * spacing * density_fade(n)
                    if slider == 0.0:
                        v_push0 = grip_step_faded(vec_x(0.0), vec_x(240.0), drag, 1.0, spacing, 0.0, n)
                        v_stop0 = grip_step_faded(vec_x(20.0), vec_x(0.0), drag, 1.0, spacing, 0.0, n)
                        compose_ok &= (
                            bool(np.allclose(v_push0, vec_x(0.0), atol=1e-12, rtol=0.0))
                            and bool(np.allclose(v_stop0, vec_x(20.0), atol=1e-12, rtol=0.0))
                        )
                        continue
                    for speed in (120.0, 180.0, 240.0):
                        v_one = grip_step_faded(vec_x(0.0), vec_x(speed), drag, 1.0, spacing, slider, n)
                        disp_one = float(np.linalg.norm(v_one)) * STEP
                        compose_ok &= bool(np.all(np.isfinite(v_one))) and disp_one <= expected_max_disp + 1e-12
                        v_cont = vec_x(0.0)
                        for _ in range(60):
                            v_cont = grip_step_faded(v_cont, vec_x(speed), drag, 1.0, spacing, slider, n)
                            disp_cont = float(np.linalg.norm(v_cont)) * STEP
                            compose_ok &= bool(np.all(np.isfinite(v_cont))) and disp_cont <= expected_max_disp + 1e-12
                            v_cont = v_cont * visc_damping

    # Fine へら 120mm/s（既定 2.0 および最大スライダー 3.0）: 過密時は 120mm/s 未満で滑り、既に 120mm/s の粒子は減速
    slip_ok = True
    for slider, expected_floor_speed in ((SPATULA_MAX_STEP_DISPLACEMENT_SPACING, 22.5), (3.0, 45.0)):
        v_from_rest = grip_step_faded(vec_x(0.0), vec_x(120.0), SPATULA_STIRRER_DRAG, 1.0, 0.50, slider, end_n)
        carried_speed = float(np.linalg.norm(v_from_rest))
        v_moving = grip_step_faded(vec_x(120.0), vec_x(120.0), SPATULA_STIRRER_DRAG, 1.0, 0.50, slider, end_n)
        decel_speed = float(np.linalg.norm(v_moving))
        slip_ok &= (
            bool(np.isclose(carried_speed, expected_floor_speed, atol=1e-9, rtol=0.0))
            and carried_speed < 120.0
            and decel_speed < 120.0
        )

    passed = constants_ok and resources_wired and shader_wired and normal_ok and monotone_ok and runaway_ok and floor_ok and compose_ok and slip_ok
    print(
        f"181 stirrer grip density fade: {'PASS' if passed else 'FAIL'} "
        f"start={start_n} end={end_n} floor={floor_val:g} "
        f"fade@{runaway_neighbor_threshold}={fade_at_runaway:.3f} (FineSpatula={fine_spatula_speed_at_runaway:.1f}mm/s < {rod_safe_speed:.1f}mm/s) "
        f"predictUAV={predict_uav_count} "
        f"wired(res/shader)={resources_wired}/{shader_wired} "
        f"checks(const/normal/mono/runaway/floor/compose/slip)={constants_ok}/{normal_ok}/{monotone_ok}/{runaway_ok}/{floor_ok}/{compose_ok}/{slip_ok}"
    )
    return passed


def check_press_window_cooling_hold(waxes):
    # 項目174: 注ぎ完了〜押印完了の冷却ホールド（PressWindowCoolingScale = 0.25）の配線、
    # 項目167（pressWindowOpened）との独立性、UAV数維持、および ΔT スケーリングと熱収支のCPU検証。
    state_cs = (ASSETS / "WaxFluidSimulation.State.cs").read_text(encoding="utf-8")
    resources_cs = (ASSETS / "WaxFluidSimulation.Resources.cs").read_text(encoding="utf-8")

    bind_match = re.search(r"updateTemperature = Bind\((.*?)\);", resources_cs, re.DOTALL)
    uav_count = len(re.findall(r'\("_', bind_match[1])) if bind_match else -1

    hold_expr = re.search(r"bool coolingHoldActive =([^;]+);", FLUID)
    independent_of_167 = hold_expr is not None and "pressWindowOpened" not in hold_expr[1]

    wired = (
        PRESS_WINDOW_COOLING_SCALE == 0.25
        and 'Shader.PropertyToID("_CoolingScale")' in FLUID
        and "ApplyEffectiveCoolingScale" in FLUID
        and "ResetCoolingHoldState" in FLUID
        and "ResetCoolingHoldState" in state_cs
        and "pressCoolingHoldStartedPress" in FLUID
        and "pressCoolingHoldCompleted" in FLUID
        and "pouredPoolCaptured" in FLUID
        and "pouredPoolCaptured" in state_cs
        and "embossHeatingActive" in FLUID
        and "RimEmbossHeaterActive" in FLUID
        and independent_of_167
        and "float _CoolingScale;" in SHADER
        and "float thermalStep = _Step * coolingScale;" in SHADER
        and "exp(-rate * thermalStep)" in SHADER
        and "float x = rate * thermalStep;" in SHADER
        and "trayRate * thermalStep" in SHADER
        and "_TemperatureDeltas[id] * coolingScale" in SHADER
        and uav_count == 8
    )

    def scaled_step(t, base, external, contact, scale, cooling=BASE_COOLING):
        return thermal_exchange(t, base, external, contact, cooling=cooling, scale=scale)

    # 1) 1ステップ ΔT 比（外気のみ／大理石／シリコン／ヘッド接触）
    tenacious = waxes["Tenacious"]
    ratios = {}
    for label, ext, contact in (
        ("air", AIR, 0.),
        ("marble", AIR, MARBLE),
        ("silicone", AIR, SILICONE),
        ("head", AIR + HEAD, 0.),
    ):
        t0 = np.array([80.])
        t_full, _ = scaled_step(t0, BASE_INITIAL, ext, contact, 1.0)
        t_hold, _ = scaled_step(t0, BASE_INITIAL, ext, contact, PRESS_WINDOW_COOLING_SCALE)
        ratios[label] = float((t_hold[0] - 80.) / (t_full[0] - 80.))
    ratio_ok = all(abs(r - PRESS_WINDOW_COOLING_SCALE) <= 0.005 for r in ratios.values())

    # 2) 熱収支（scale = 0.25 でも蝋 + 台の残差 < 粒子数 / HEAT_SCALE）。
    # 45℃の粒子で冷却下限が従来式を上回る場合だけ追加放熱があり、その下限は scale の対象外。
    t_old = np.array([45., 52., 61.])
    t_after, b_after = scaled_step(t_old, BASE_INITIAL, BULK, MARBLE, PRESS_WINDOW_COOLING_SCALE, cooling=0.)
    rate = BULK + MARBLE
    target = (BULK * AMBIENT + MARBLE * BASE_INITIAL) / rate
    thermal_step = STEP * PRESS_WINDOW_COOLING_SCALE
    mean = target + (t_old - target) * -expm1(-rate * thermal_step) / (rate * thermal_step)
    air_loss = BULK * thermal_step * (mean - AMBIENT).sum()
    expected = target + (t_old - target) * np.exp(-rate * thermal_step)
    tail_loss = max(0., expected[0] - (t_old[0] - COOLING_TAIL_SPEED * STEP))
    expected[0] -= tail_loss
    residual = float((t_after - t_old).sum() + BATCH * BASE_RATIO * (b_after - BASE_INITIAL) + air_loss + tail_loss)
    balance_ok = abs(residual) < len(t_old) / HEAT_SCALE and np.allclose(t_after, expected, rtol=0, atol=1e-10)

    # 3) 1.5秒押印降下（大理石＋終盤0.4秒ヘッド接触）での温度低下比較と窓終了後の通常復帰
    def simulate_press(hold_enabled):
        t = np.array([84.])
        base = BASE_INITIAL
        total_steps = round(1.5 / STEP)
        head_start = total_steps - round(0.4 / STEP)
        for s in range(total_steps):
            ext = AIR + (HEAD if s >= head_start else 0.)
            scale = PRESS_WINDOW_COOLING_SCALE if hold_enabled else 1.0
            t, base = scaled_step(t, base, ext, MARBLE, scale)
        at_press_end = float(t[0])
        # 押印完了後は scale = 1.0 で通常冷却へ戻る
        t_after_step, _ = scaled_step(t, base, AIR, MARBLE, 1.0)
        return at_press_end, float(t_after_step[0] - t[0])

    end_normal, post_normal = simulate_press(False)
    end_hold, post_hold = simulate_press(True)
    drop_normal = 84. - end_normal
    drop_hold = 84. - end_hold
    press_ratio = drop_hold / drop_normal
    log_ratio = float(np.log((end_hold - AMBIENT) / (84. - AMBIENT))
                      / np.log((end_normal - AMBIENT) / (84. - AMBIENT)))
    press_ok = (abs(log_ratio - PRESS_WINDOW_COOLING_SCALE) <= 0.005
                and end_hold > tenacious.solid > AMBIENT
                and end_hold > end_normal > AMBIENT
                and post_hold < post_normal < 0.)

    # 4) スプーン内の加熱・冷却はスケール対象外（contained は常に 1.0）
    spoon_ok = "(!contained && _ReheatSide == 0 && _EmbossHeat.x == 0.0 && _RimHeaterZone.x <= 0.5)" in SHADER

    passed = wired and ratio_ok and balance_ok and press_ok and spoon_ok
    print(
        f"174 press window cooling hold: {'PASS' if passed else 'FAIL'} "
        f"scale={PRESS_WINDOW_COOLING_SCALE:g}, uav={uav_count}, independent167={independent_of_167}, "
        f"dtRatio(air/marble/silicone/head)={ratios['air']:.4f}/{ratios['marble']:.4f}/{ratios['silicone']:.4f}/{ratios['head']:.4f}, "
        f"balanceResidual={residual:.8f}, "
        f"press1.5s(84C→normal/hold)={end_normal:.2f}/{end_hold:.2f}C (drop {drop_normal:.2f}→{drop_hold:.2f}C, ratio={press_ratio:.3f}, logRatio={log_ratio:.4f}), "
        f"spoonExcluded={spoon_ok}, wired={wired}"
    )
    return passed


def check_marble_mix_scale():
    # 項目176: マーブル混ざり具合の分離調整（スプーン内倍率／注ぎ・池倍率＋GUIスライダー）の配線とCPU確認。
    color_cs = (ASSETS / "WaxParticleColor.cs").read_text(encoding="utf-8")
    resources_cs = (ASSETS / "WaxFluidSimulation.Resources.cs").read_text(encoding="utf-8")
    controls_cs = (ASSETS / "WaxFluidDemo.Controls.cs").read_text(encoding="utf-8")

    default_stir = number(color_cs, "DefaultStirMixScale")
    default_pour = number(color_cs, "DefaultPourMixScale")
    min_scale = number(color_cs, "MinMixScale")
    max_scale = number(color_cs, "MaxMixScale")
    step_scale = number(color_cs, "MixScaleStep")
    default_diff = number(color_cs, "DefaultDiffusion")
    default_stirring = number(color_cs, "DefaultStirringExchange")
    color_units = 1 << 24

    constants_ok = (
        default_stir == 1.0
        and default_pour == 0.5
        and min_scale == 0.0
        and max_scale == 3.0
        and step_scale == 0.05
    )

    bind_match = re.search(r"exchangeColors = Bind\((.*?)\);", resources_cs, re.DOTALL)
    uav_count = len(re.findall(r'\("_', bind_match[1])) if bind_match else -1

    sim_wired = (
        'Shader.PropertyToID("_StirMixScale")' in FLUID
        and 'Shader.PropertyToID("_PourMixScale")' in FLUID
        and "internal float StirMixScale { get; private set; } = WaxParticleColor.DefaultStirMixScale;" in FLUID
        and "internal float PourMixScale { get; private set; } = WaxParticleColor.DefaultPourMixScale;" in FLUID
        and "internal void SetColorMixScales(float stirMixScale, float pourMixScale)" in FLUID
        and "solver.SetFloat(ShaderId.StirMixScale, StirMixScale);" in FLUID
        and "solver.SetFloat(ShaderId.PourMixScale, PourMixScale);" in FLUID
        and "SetColorMixScales(StirMixScale, PourMixScale);" in resources_cs
        and "bool mixScaleActive = spoonActive ? (StirMixScale > 0f || PourMixScale > 0f) : PourMixScale > 0f;" in FLUID
        and uav_count == 8
    )

    exchange_match = re.search(r"void ExchangeColors\b.*?\n\}", SHADER, re.DOTALL)
    exchange_body = exchange_match[0] if exchange_match else ""
    glitter_match = re.search(r"if \(any\(glitterDifference\)\)(.*?)\n                    \}", exchange_body, re.DOTALL)
    glitter_body = glitter_match[1] if glitter_match else ""

    shader_wired = (
        "float _StirMixScale;" in SHADER
        and "float _PourMixScale;" in SHADER
        and "bool contained = _SpoonActive && particle.w < 0.5;" in exchange_body
        and "bool neighborContained = _SpoonActive && neighborParticle.w < 0.5;" in exchange_body
        and "float mixScale = contained == neighborContained" in exchange_body
        and "? (contained ? _StirMixScale : _PourMixScale)" in exchange_body
        and ": min(_StirMixScale, _PourMixScale);" in exchange_body
        and "float fraction = saturate((_ColorDiffusion + _ColorStirring * agitation) * mixScale * _Step)" in exchange_body
        and "mixScale" not in glitter_body
    )

    gui_wired = (
        "stirMixScaleText" in controls_cs
        and "pourMixScaleText" in controls_cs
        and "DrawTuningSlider(stirMixScaleText.Get(fluid.StirMixScale" in controls_cs
        and "DrawTuningSlider(pourMixScaleText.Get(fluid.PourMixScale" in controls_cs
        and controls_cs.count("WaxParticleColor.MinMixScale, WaxParticleColor.MaxMixScale") >= 2
        and "WaxParticleColor.MixScaleStep" in controls_cs
        and "SnapMixScale(" in controls_cs
        and "fluid.SetColorMixScales(stirMixScale, pourMixScale);" in controls_cs
    )

    def pair_scale(spoon_active, w_a, w_b, stir_scale, pour_scale):
        contained_a = spoon_active and (w_a < 0.5)
        contained_b = spoon_active and (w_b < 0.5)
        if contained_a == contained_b:
            return stir_scale if contained_a else pour_scale
        return min(stir_scale, pour_scale)

    def color_transfer(diff_rate, stir_rate, agitation, mix_scale, weight, denom, c_a, c_b):
        frac = float(np.clip((diff_rate + stir_rate * agitation) * mix_scale * STEP, 0.0, 1.0)) * weight / denom
        return int(np.trunc((c_b - c_a) * frac))

    # 1) 場所判定とペア倍率選択（既定 1.0/0.5 および反転 0.4/2.0、_SpoonActive=False 時含む）
    loc_ok = True
    for stir_s, pour_s in ((default_stir, default_pour), (0.4, 2.0)):
        min_s = min(stir_s, pour_s)
        loc_ok &= (
            pair_scale(True, 0.0, 0.0, stir_s, pour_s) == stir_s
            and pair_scale(True, 1.0, 1.0, stir_s, pour_s) == pour_s
            and pair_scale(True, 0.0, 1.0, stir_s, pour_s) == min_s
            and pair_scale(True, 1.0, 0.0, stir_s, pour_s) == min_s
            and pair_scale(False, 0.0, 0.0, stir_s, pour_s) == pour_s
            and pair_scale(False, 0.0, 1.0, stir_s, pour_s) == pour_s
        )

    # 2) 1.0/1.0 のとき全4パターン（静止・撹拌）で従来式と厳密一致
    c_red = int(round(0.55 * color_units))
    c_gold = int(round(0.83 * color_units))
    equiv_ok = True
    for w_a, w_b in ((0.0, 0.0), (1.0, 1.0), (0.0, 1.0), (1.0, 0.0)):
        for ag in (0.0, 0.5, 1.0):
            s = pair_scale(True, w_a, w_b, 1.0, 1.0)
            t_new = color_transfer(default_diff, default_stirring, ag, s, 0.8, 1.5, c_red, c_gold)
            t_old = color_transfer(default_diff, default_stirring, ag, 1.0, 0.8, 1.5, c_red, c_gold)
            equiv_ok &= (t_new == t_old)

    # 3) 既定値 (1.0 / 0.5) での実効交換比（撹拌中スプーン内は従来一致、1.5倍設定時は増加、注ぎ/池は低下、境界は小さい方）
    t_stir_def = color_transfer(default_diff, default_stirring, 1.0, pair_scale(True, 0.0, 0.0, default_stir, default_pour), 0.8, 1.5, c_red, c_gold)
    t_stir_old = color_transfer(default_diff, default_stirring, 1.0, 1.0, 0.8, 1.5, c_red, c_gold)
    t_stir_boost = color_transfer(default_diff, default_stirring, 1.0, 1.5, 0.8, 1.5, c_red, c_gold)
    t_pour_def = color_transfer(default_diff, 0.0, 0.0, pair_scale(True, 1.0, 1.0, default_stir, default_pour), 0.8, 1.5, c_red, c_gold)
    t_pour_old = color_transfer(default_diff, 0.0, 0.0, 1.0, 0.8, 1.5, c_red, c_gold)
    t_cross_def = color_transfer(default_diff, default_stirring, 1.0, pair_scale(True, 0.0, 1.0, default_stir, default_pour), 0.8, 1.5, c_red, c_gold)
    t_cross_same_pour = color_transfer(default_diff, default_stirring, 1.0, default_pour, 0.8, 1.5, c_red, c_gold)
    ratio_ok = (t_stir_def == t_stir_old > 0 and t_stir_boost > t_stir_old and 0 < t_pour_def < t_pour_old and t_cross_def == t_cross_same_pour)

    # 4) 0.0/0.0 で交換ゼロ、3.0/3.0 最大撹拌 (12/s) で総量保存と [0, 2^24] 範囲維持
    t_zero = color_transfer(0.10, 12.0, 1.0, pair_scale(True, 0.0, 0.0, 0.0, 0.0), 1.0, 1.0, c_red, c_gold)
    t_max = color_transfer(0.10, 12.0, 1.0, pair_scale(True, 0.0, 0.0, max_scale, max_scale), 1.0, 1.0, 0, color_units)
    a_after = 0 + t_max
    b_after = color_units - t_max
    bounds_ok = (t_zero == 0 and a_after + b_after == color_units and 0 <= a_after <= color_units and 0 <= b_after <= color_units)

    # 5) 0.05 刻みスナップ（float32 で 0.00〜3.00 の全61段階が完全一致）
    inv_step = np.float32(round(1.0 / step_scale))
    snap_ok = True
    for i in range(61):
        v = np.float32(i) / inv_step
        snapped = np.float32(np.clip(np.round(v * inv_step) / inv_step, np.float32(min_scale), np.float32(max_scale)))
        snap_ok &= bool(snapped == v)

    passed = constants_ok and sim_wired and shader_wired and gui_wired and loc_ok and equiv_ok and ratio_ok and bounds_ok and snap_ok
    print(
        f"176 marble mix scale: {'PASS' if passed else 'FAIL'} "
        f"defaults={default_stir:g}/{default_pour:g} range={min_scale:g}..{max_scale:g} step={step_scale:g} "
        f"uav={uav_count} stir={t_stir_def}(old {t_stir_old}) pour={t_pour_def}(old {t_pour_old}) cross={t_cross_def} "
        f"wired(sim/shader/gui)={sim_wired}/{shader_wired}/{gui_wired} "
        f"checks(const/loc/equiv/ratio/bounds/snap)={constants_ok}/{loc_ok}/{equiv_ok}/{ratio_ok}/{bounds_ok}/{snap_ok}"
    )
    return passed


def check_long_solid_support():
    # Fine: a grounded foot, then a 0.75 mm pitch horizontal branch, with
    # exactly one neighbor edge per link (support radius = 1 mm).
    spacing = 0.5
    radius = spacing * (0.53 / 1.12)
    support = 2 * spacing
    positions = np.array([[-24.0, radius, 0.0]] + [
        [-24.0 + (i - 1) * 0.75, radius + 0.75, 0.0] for i in range(1, 65)
    ])
    offset = positions[:, None] - positions[None, :]
    adjacency = np.sum(offset * offset, axis=2) < support * support
    np.fill_diagonal(adjacency, False)
    expected_edges = np.abs(np.arange(len(positions))[:, None] - np.arange(len(positions))[None, :]) == 1
    passes = int(number(FLUID, "SolidSupportPropagationPasses"))
    chunk_passes = int(number(FLUID, "SolidSupportChunkPasses"))

    def propagate(solid, pass_count):
        supported = solid & (positions[:, 1] <= radius + 0.001)
        for _ in range(pass_count):
            supported |= solid & (adjacency @ supported)
        return supported

    solid = np.ones(len(positions), dtype=bool)
    supported = propagate(solid, passes)
    # Predict begins from rest. A mobile solid gets gravity and is above the floor.
    predict_drift = np.where(supported, 0.0, 180.0 * STEP * STEP)
    solid[8] = False  # Remelt one bridge particle and sever the support path.
    cut_support = propagate(solid, passes)
    passed = (np.array_equal(adjacency, expected_edges) and np.all(supported)
              and predict_drift.max() == 0.0 and np.all(cut_support[:8]) and not np.any(cut_support[8:]))
    print(f"191c long solid support: {'PASS' if passed else 'FAIL'} "
          f"edges={len(positions)-1} passes={passes} supported={supported.sum()}/{len(positions)} "
          f"tip_predict_drift={predict_drift[-1]:.6f}mm cut_supported={cut_support.sum()}")

    # 210: compare each chunked result with the full pass budget. A change
    # only in the first pass of a chunk must keep the next chunk enabled.
    def propagate_chunks(solid):
        current = solid & (positions[:len(solid), 1] <= radius + 0.001)
        if not np.any(solid):
            return current, 0
        neighbors = adjacency[:len(solid), :len(solid)]
        budget = min(passes, 2 * (len(solid) // 2))
        executed = 0
        while executed < budget:
            changed = False
            for _ in range(min(chunk_passes, budget - executed)):
                nxt = current | (solid & (neighbors @ current))
                changed |= not np.array_equal(current, nxt)
                current = nxt
                executed += 1
            if not changed:
                break
        return current, executed

    chunk_ok = chunk_passes == 8
    for bridge, expected in [(0, 8), (2, 16), (8, 16), (9, 16), (None, 64)]:
        phase = np.ones(len(positions), dtype=bool)
        if bridge is not None:
            phase[bridge] = False
        result, executed = propagate_chunks(phase)
        chunk_ok &= executed == expected and np.array_equal(result, propagate(phase, passes))
    liquid, executed = propagate_chunks(np.zeros(len(positions), dtype=bool))
    chunk_ok &= executed == 0 and not np.any(liquid)
    short = np.ones(11, dtype=bool)
    result, executed = propagate_chunks(short)
    chunk_ok &= executed == 10 and np.all(result)
    print(f"210 solid support chunks: {'PASS' if chunk_ok else 'FAIL'} "
          f"chunk={chunk_passes} liquid=0 unsupported=8 cut=16 long=64 short=10")
    passed &= chunk_ok
    # 193-3: one anchor, then exactly 65 neighbor edges. At a right-angle
    # turn the diagonal distance exceeds the support radius, so no shortcut exists.
    for bent in (False, True):
        boundary = np.array([
            [(i - min(i, 32)) * 0.75, radius + min(i, 32) * 0.75, 0.0]
            if bent else [0.0, radius + i * 0.75, 0.0]
            for i in range(66)
        ])
        offset = boundary[:, None] - boundary[None, :]
        adjacency = np.sum(offset * offset, axis=2) < support * support
        np.fill_diagonal(adjacency, False)
        expected_edges = np.abs(np.arange(66)[:, None] - np.arange(66)[None, :]) == 1
        positions = boundary
        supported = propagate(np.ones(66, dtype=bool), passes)
        tip_drift = 0.0 if supported[-1] else 180.0 * STEP * STEP
        boundary_pass = (passes == 64 and np.array_equal(adjacency, expected_edges)
                         and np.all(supported[:65]) and not supported[65] and tip_drift > 0.0)
        print(f"193-3 {'L-shaped' if bent else 'straight'} 65-edge support: "
              f"{'PASS' if boundary_pass else 'FAIL'} supported={supported.sum()}/66 "
              f"tip_predict_drift={tip_drift:.6f}mm")
        passed &= boundary_pass
    return passed


def check_gui_product_separation():
    # 項目191d: Unity の操作確認に先立ち、C# の入口と gate の配線を確認する。
    sources = {path.name: path.read_text(encoding="utf-8") for path in ASSETS.glob("*.cs")}
    demo = sources["WaxFluidDemo.cs"]
    gui = sources["WaxFluidDemo.Gui.cs"]
    coatings = sources["WaxFluidDemo.SurfaceCoatings.cs"]
    tests_tab = re.search(r"case ControlTab.Tests:(.*?)case ControlTab.Tools:", gui, re.DOTALL)
    powder_calls = sum(source.count("DrawPowderControls();") for source in sources.values())
    powder_writers = [
        name for name, source in sources.items() if not source.startswith("#if UNITY_EDITOR")
        for value in re.findall(r"\bPowder\s*=(?!=)\s*([^;]+);", source) if value.strip() != "null"
    ]
    powder_controls = re.search(r"private void DrawPowderControls\(\)(.*?)private void DrawPenControls\(", coatings, re.DOTALL)
    pen_controls = re.search(
        r"private void DrawSurfaceCoatingControls\(\)\s*\{\s*"
        r"DrawInstantCoolDebugControls\(\);\s*DrawPenControls\(\);\s*\}", coatings)
    powder_ok = (tests_tab is not None and "if (!meltingMode) DrawPowderControls();" in tests_tab[1]
                 and powder_calls == 1 and powder_writers == ["WaxFluidDemo.SurfaceCoatings.cs"]
                 and powder_controls is not None and "densityRenderer.Powder =" in powder_controls[1]
                 and pen_controls is not None and "DrawSurfaceCoatingControls();" in gui
                 and "DrawSurfaceCoatingControls();" in sources["WaxFluidDemo.Gui.CloseView.cs"])
    print(f"191d powder isolation: {'PASS' if powder_ok else 'FAIL'} "
          f"runtime_gui_calls={powder_calls} writers={powder_writers}")

    pause_gate = re.search(
        r"HandleKeyboard\(\);\s*HandlePointer\(\);\s*bool advanced = false;\s*"
        r"if \(!paused\)\s*\{\s*if \(spoonStationMotion.IsMoving\)\s*\{\s*"
        r"spoonStationMotion.Advance\(Time.unscaledDeltaTime\);\s*"
        r"fluid.SetSpoonPose\([^;]*spoonStationMotion.Offset\);", demo)
    motion_calls = sum(source.count("spoonStationMotion.Advance(") for source in sources.values())
    pause_ok = pause_gate is not None and motion_calls == 1
    print(f"191d spoon station pause gate: {'PASS' if pause_ok else 'FAIL'} "
          f"after_input_inside_unpaused={pause_gate is not None} advance_calls={motion_calls}")
    return powder_ok and pause_ok


def check_floating_solid_support(waxes):
    # 184: 接地連結伝播と前後比較CPUシミュレーション。187B: 固体なしの間接ディスパッチ停止。
    resources_cs = (ASSETS / "WaxFluidSimulation.Resources.cs").read_text(encoding="utf-8")
    consolidated_cs = (ASSETS / "WaxConsolidatedChecks.cs").read_text(encoding="utf-8")

    def bind_uav_count(var_name):
        match = re.search(rf"{var_name} = Bind\((.*?)\);", resources_cs, re.DOTALL)
        return len(re.findall(r'\("_', match[1])) if match else -1

    predict_uav = bind_uav_count("predict")
    init_uav = bind_uav_count("initSolidSupport") + len(re.findall(
        r'solver\.SetBuffer\(initSolidSupport, "_', resources_cs))
    prop_uav = bind_uav_count("propagateSolidSupport")
    new_buffer_count = len(re.findall(r"\bnew ComputeBuffer\(", resources_cs))
    graphics_buffer_count = len(re.findall(r"\bnew GraphicsBuffer\(", resources_cs))
    passes = int(number(FLUID, "SolidSupportPropagationPasses"))

    wired = (
        predict_uav == 5
        and init_uav == 4
        and prop_uav == 5
        and passes == 64
        and new_buffer_count == 22 + 1  # 187B-1: grounded-pool flag; 239b1: particle kind SRV.
        and "particleKindsBuffer = new ComputeBuffer(Capacity, sizeof(uint));" in resources_cs
        and "StructuredBuffer<uint> _ParticleKinds;" in SHADER.splitlines()
        and graphics_buffer_count == 2  # 211: split for the no-offset GraphicsBuffer DispatchIndirect overload.
        and "new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 3, sizeof(uint))" in resources_cs
        and "solidSupportDispatchNext = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 3, sizeof(uint))" in resources_cs
        and 'solver.SetBuffer(resetSolidSupportDispatch, "_SolidSupportDispatchNext", solidSupportDispatchNext);' in resources_cs
        and 'solver.SetBuffer(finishSolidSupportChunk, "_SolidSupportDispatchNext", solidSupportDispatchNext);' in resources_cs
        and "new ComputeBuffer(PourCountBufferLength + 1, sizeof(int))" in resources_cs
        and number(FLUID, "PourCountBufferLength") == 5
        and 'solver.SetBuffer(resetSolidSupportDispatch, "_PourCount", pourCount);' in resources_cs
        and '("_Scratch", scratch), ("_PourCount", pourCount)' in resources_cs
        and 'finishSolidSupportChunk = solver.FindKernel("FinishSolidSupportChunk");' in resources_cs
        and 'solver.SetBuffer(finishSolidSupportChunk, "_SolidSupportDispatch", solidSupportDispatch);' in resources_cs
        and 'solver.SetBuffer(finishSolidSupportChunk, "_PourCount", pourCount);' in resources_cs
        and 'solver.SetBuffer(resetSolidSupportDispatch, "_SolidSupportDispatch", solidSupportDispatch);' in resources_cs
        and 'solver.SetBuffer(initSolidSupport, "_SolidSupportDispatch", solidSupportDispatch);' in resources_cs
        and "#pragma kernel ResetSolidSupportDispatch" in SHADER
        and "#pragma kernel InitSolidSupport" in SHADER
        and "#pragma kernel PropagateSolidSupport" in SHADER
        and "#pragma kernel FinishSolidSupportChunk" in SHADER
        and "RWBuffer<uint> _SolidSupportDispatch;" in SHADER
        and "_SolidSupportDispatch[0] = 0u;" in SHADER
        and "_SolidSupportDispatch[1] = 1u;" in SHADER
        and "_SolidSupportDispatch[2] = 1u;" in SHADER
        and "_SolidSupportDispatchNext[0] = 0u;" in SHADER
        and "_SolidSupportDispatchNext[1] = 1u;" in SHADER
        and "_SolidSupportDispatchNext[2] = 1u;" in SHADER
        and "RWBuffer<uint> _SolidSupportDispatchNext;" in SHADER
        and "static const uint SupportChangedIndex = 5u;" in SHADER
        and SHADER.count("_PourCount[SupportChangedIndex] = 0;") == 2
        and "if (found) InterlockedOr(_PourCount[SupportChangedIndex], 1);" in SHADER
        and "_SolidSupportDispatchNext[0] = _PourCount[SupportChangedIndex] != 0 ? _SolidSupportDispatch[0] : 0u;" in SHADER
        and "if (_ThermalState[id].z <= 0.5 || particle.w >= WaxOutsideTray)" in SHADER
        and "InterlockedOr(supportGroupHasSolid, 1u);" in SHADER
        and "if (lane == 0u && supportGroupHasSolid != 0u)" in SHADER
        and "InterlockedMax(_SolidSupportDispatch[0], ((uint)_ParticleCount + 63u) / 64u);" in SHADER
        and "StructuredBuffer<float> _PredictSupport;" in SHADER
        and "int _SupportPass;" in SHADER
        and "bool IsSolidDirectlyAnchored(" in SHADER
        and "void InitSolidSupport(" in SHADER
        and "void PropagateSolidSupport(" in SHADER
        and "if (_SupportGridValid == 0) return true;" in SHADER
        and "return _PredictSupport[id] > 0.5;" in SHADER
        and "w > 1.5 || w < -0.5" in SHADER
        and "predicted.w < 0.5 ? -1.0 : 2.0" in SHADER
        and "particle.w < 0.5 ? -1.0 : 2.0" in SHADER
        and "else if (particle.w < -0.5) particle.w = 0.0;" in SHADER
        and 'solver.SetBuffer(predict, "_PredictSupport", lambdas);' in resources_cs
        and 'solver.SetBuffer(propagateSolidSupport, "_PredictCellHeads", cellHeads);' in resources_cs
        and 'solver.SetBuffer(propagateSolidSupport, "_PredictNext", next);' in resources_cs
        and "if (!surfaceGridCurrent) EnsureSurfaceGrid();" in FLUID
        and "solver.Dispatch(initSolidSupport, particleGroups, 1, 1);" in FLUID
        and re.search(r"solver.Dispatch\(resetSolidSupportDispatch, 1, 1, 1\);\s*"
                      r"solver.Dispatch\(initSolidSupport, particleGroups, 1, 1\);", FLUID) is not None
        and "Mathf.Min(SolidSupportPropagationPasses, 2 * (Count / 2))" in FLUID
        and "chunk += SolidSupportChunkPasses" in FLUID
        and "Mathf.Min(chunk + SolidSupportChunkPasses, supportPasses)" in FLUID
        and "GraphicsBuffer chunkArgs = chunk == 0 ? solidSupportDispatch : solidSupportDispatchNext;" in FLUID
        and "solver.SetInt(ShaderId.SupportPass, pass & 1);" in FLUID
        and "solver.DispatchIndirect(propagateSolidSupport, chunkArgs);" in FLUID
        and re.search(r"if \(end < supportPasses\)\s*solver.Dispatch\(finishSolidSupportChunk, 1, 1, 1\);", FLUID)
        is not None
        and "WaxFloatingParticlesChecks.RunCore" in consolidated_cs
        and "!WaxFloatingParticlesChecks.IsRunning" in consolidated_cs
    )

    wax = waxes["Tenacious"]

    def run_support_sim(positions, temps, mode, steps=360):
        pos = np.array(positions, dtype=float)
        vel = np.zeros_like(pos)
        t_arr = np.array(temps, dtype=float)
        solid = t_arr <= wax.solid
        exp = np.ones(len(pos), dtype=float)
        rem = np.full(len(pos), FRESH_SECONDS)
        base = BASE_INITIAL
        n = len(pos)
        for step in range(steps):
            contact = np.clip(1.0 - (pos[:, 1] - RADIUS) / SPACING, 0.0, 1.0)
            fresh = (rem > 0.5 * STEP) | (rem < 0.0)
            air, tray = cooling_rates(t_arr, wax.melting, exp, MARBLE, contact, fresh)
            t_arr, base = thermal_exchange(t_arr, base, air, tray)
            solid |= t_arr <= wax.solid
            solid &= t_arr < wax.melting

            supported = np.zeros(n, dtype=bool)
            if step == 0:
                supported[:] = True
            elif mode == "before":
                cells = np.clip(np.floor((pos - GRID_MIN) / SUPPORT).astype(int), 0, GRID_SIZE - 1)
                for i in range(n):
                    if not solid[i]:
                        continue
                    if pos[i, 1] <= RADIUS + 0.001:
                        supported[i] = True
                        continue
                    other = np.all(np.abs(cells - cells[i]) <= 1, axis=1)
                    other[i] = False
                    if np.any(other):
                        supported[i] = True
            else:
                supported[solid & (pos[:, 1] <= RADIUS + 0.001)] = True
                offset_all = pos[:, None] - pos[None, :]
                adj = np.sum(offset_all * offset_all, axis=2) < SUPPORT * SUPPORT
                np.fill_diagonal(adj, False)
                for _ in range(passes):
                    need = solid & (~supported)
                    if not np.any(need):
                        break
                    nxt = supported.copy()
                    nxt[need] = (adj @ supported)[need] > 0
                    if np.array_equal(nxt, supported):
                        break
                    supported = nxt

            active = (~solid) | (solid & (~supported))
            pred = pos.copy()
            pred[active] += STEP * (vel[active] - np.array([0.0, 180.0 * STEP, 0.0]))
            pred[active, 1] = np.maximum(pred[active, 1], RADIUS)

            for _ in range(ITERATIONS):
                offset, dist, w = PourProbe.neighbors(pred)
                grad = (GRADIENT_SCALE * np.maximum(0.0, 1.0 - dist / SUPPORT) ** 2
                        / np.maximum(dist, 1e-4))[:, :, None] * offset
                gsq = np.sum(grad[:, active] ** 2, axis=(1, 2)) + np.sum(grad.sum(axis=1) ** 2, axis=1)
                comp = np.maximum(0.0, (1.0 + w.sum(axis=1)) / REST_DENSITY - 1.0)
                lam = np.where(active, -comp / (gsq + 0.015), 0.0)
                rep = -0.006 * SPACING ** 2 * (w / 0.91 ** 3) ** 4
                coh = 0.75 * SPACING ** 2 * np.clip((dist / SPACING - 0.95) / 0.45, 0.0, 1.0)
                corr = (((lam[:, None] + lam + rep + coh)[:, :, None]) * grad).sum(axis=1)
                corr *= np.minimum(1.0, 0.4 * SPACING / np.maximum(np.linalg.norm(corr, axis=1), 1e-4))[:, None]
                cand = pred + corr
                a_idx = np.flatnonzero(active)
                for si in np.flatnonzero(solid):
                    delta = cand[a_idx] - pred[si]
                    d = np.linalg.norm(delta, axis=1)
                    mask = (a_idx != si) & (d < 2.0 * RADIUS)
                    if np.any(mask):
                        dm = d[mask]
                        nrm = np.where(dm[:, None] > 1e-4, delta[mask] / np.maximum(dm[:, None], 1e-4), [0.0, 1.0, 0.0])
                        cand[a_idx[mask]] += (2.0 * RADIUS - dm)[:, None] * nrm
                liq_idx = np.flatnonzero(~solid)
                ms_idx = np.flatnonzero(solid & (~supported))
                if len(ms_idx) and len(liq_idx):
                    for mi in ms_idx:
                        delta = cand[mi] - pred[liq_idx]
                        d = np.linalg.norm(delta, axis=1)
                        mask = d < 2.0 * RADIUS
                        if np.any(mask):
                            dm = d[mask]
                            nrm = np.where(dm[:, None] > 1e-4, delta[mask] / np.maximum(dm[:, None], 1e-4), [0.0, 1.0, 0.0])
                            cand[mi] += ((2.0 * RADIUS - dm)[:, None] * nrm).sum(axis=0)
                pred[active] = cand[active]
                pred[active, 1] = np.maximum(pred[active, 1], RADIUS)

            new_vel = np.zeros_like(vel)
            new_vel[active] = (pred[active] - pos[active]) / STEP
            liq = ~solid
            if np.any(liq):
                _, _, w = PourProbe.neighbors(pred)
                ws = w.sum(axis=1, keepdims=True)
                mu = wax.viscosity(t_arr)[:, None]
                ex = w @ new_vel - ws * new_vel
                v_liq = (new_vel + mu * ex / (1.0 + ws)) * np.power([POURED_RETENTION, 0.92, POURED_RETENTION], mu / 0.42)
                on_fl = pred[:, 1] < RADIUS + 0.001
                v_liq[on_fl, 0] *= 0.68
                v_liq[on_fl, 2] *= 0.68
                v_liq[on_fl, 1] = np.maximum(0.0, v_liq[on_fl, 1])
                new_vel[liq] = v_liq[liq]
            ms_fl = solid & (~supported) & (pred[:, 1] <= RADIUS + 0.001)
            new_vel[ms_fl, 1] = np.maximum(0.0, new_vel[ms_fl, 1])
            vel = new_vel
            pos = pred
        return pos

    xs, ys, zs = np.meshgrid([0, SPACING], [10.0, 10.0 + SPACING], [-SPACING, 0, SPACING], indexing="ij")
    drop12 = np.column_stack([xs.ravel(), ys.ravel(), zs.ravel()])
    drop_before = int((run_support_sim(drop12, [60.2] * 12, "before")[:, 1] > RADIUS + 2.0).sum())
    drop_after = int((run_support_sim(drop12, [60.2] * 12, "after")[:, 1] > RADIUS + 2.0).sum())

    pair2 = np.array([[-6.0, 3.0, 0.0], [-6.0 + SPACING, 3.0, 0.0]])
    pair_before = int((run_support_sim(pair2, [25.0, 25.0], "before", steps=240)[:, 1] > RADIUS + 1.0).sum())
    pair_after = int((run_support_sim(pair2, [25.0, 25.0], "after", steps=240)[:, 1] > RADIUS + 1.0).sum())

    px, py, pz = np.meshgrid(np.arange(-2, 3) * SPACING, [RADIUS, RADIUS + SPACING], np.arange(-2, 3) * SPACING, indexing="ij")
    pool = np.column_stack([px.ravel(), py.ravel(), pz.ravel()])
    both = np.vstack([pool, drop12])
    both_before = run_support_sim(both, [25.0] * len(both), "before")
    both_after = run_support_sim(both, [25.0] * len(both), "after")
    pool_drop_before = int((both_before[len(pool):, 1] > 4.0).sum())
    pool_drop_after = int((both_after[len(pool):, 1] > 4.0).sum())
    pool_drift = float(np.linalg.norm(both_after[:len(pool)] - pool, axis=1).max())

    bx, by, bz = np.meshgrid([0, SPACING], [RADIUS + k * SPACING for k in range(6)], [0, SPACING], indexing="ij")
    blk = np.vstack([np.column_stack([bx.ravel(), by.ravel(), bz.ravel()]), [2 * SPACING, RADIUS + SPACING, 0.0]])
    blk_drift = float(np.linalg.norm(run_support_sim(blk, [25.0] * len(blk), "after", steps=120) - blk, axis=1).max())

    sim_ok = (
        drop_before == 12 and drop_after == 0
        and pair_before == 2 and pair_after == 0
        and pool_drop_before == 12 and pool_drop_after == 0
        and pool_drift == 0.0 and blk_drift == 0.0
    )
    passed = wired and sim_ok
    print(
        f"184 floating solid support: {'PASS' if passed else 'FAIL'} "
        f"drop12={drop_before}->{drop_after} pair2={pair_before}->{pair_after} "
        f"poolDrop={pool_drop_before}->{pool_drop_after} poolDrift={pool_drift:.6f} blkDrift={blk_drift:.6f} "
        f"uav(predict/init/prop)={predict_uav}/{init_uav}/{prop_uav} buffers={new_buffer_count} "
        f"indirect={graphics_buffer_count} "
        f"passes={passes} wired={wired} sim={sim_ok}"
    )
    return passed


def check_forming_connection_width():
    density_compute = (ASSETS / "Resources" / "WaxDensityField.compute").read_text(encoding="utf-8")
    rim_checks = (ASSETS / "WaxRimStepOriginChecks.cs").read_text(encoding="utf-8")
    shader_width = number(density_compute, "FormingConnectionWidth")
    check_width = number(rim_checks, "FormingConnectionWidthMm")
    passed = shader_width == check_width
    print(f"221 forming connection width: {'PASS' if passed else 'FAIL'} "
          f"compute={shader_width:g} mm check={check_width:g} mm")
    return passed


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bubble-traces", type=Path, help="directory of pre-14 CPU candidate CSV files")
    bubble_pass = check_bubble_counts(parser.parse_args().bubble_traces)
    # Independent regression samples: melt, μ(T), then marble/air travel at 80°C and 100°C.
    temperatures = np.array([100., 80., 74., 72.5, 60., 50.])
    tenacious = (70, [0.387, 0.540, 0.597, 0.612, 0.754, 0.890], [0.308, 0.718], [0.331, 0.869])
    expected = {
        "Runny": (60, [0.066, 0.180, 0.243, 0.262, 0.489, 0.807], [0.369, 1.175], [0.395, 1.421]),
        "Tenacious": tenacious,
        "GlitterTenacious": tenacious,
        "Sunflower": (77, [0.484, 0.675, 0.746, 0.765, 0.940, 0.940], [0.292, 0.619], [0.316, 0.768]),
        # Item 198: recalculated with μ80=0.715 and scale=60, so the rounded μ samples are unchanged.
        "GlueGun": (85, [0.512, 0.715, 0.790, 0.810, 0.940, 0.940], [0.287, 0.594], [0.312, 0.742]),
    }
    waxes = wax_parameters()
    if waxes.keys() != expected.keys():
        raise ValueError(f"Missing waxes or test cases: {waxes.keys() ^ expected.keys()}")
    bubble_pass &= check_bubble_gate_and_heater(waxes)
    spoon_pass = check_spoon_pose()
    spoon_pass &= check_spoon_heat_cycle(waxes["Tenacious"].solid)
    spoon_pass &= check_spoon_wall_adhesion(waxes["Tenacious"], (LIMIT * SPOON_EXCHANGE + AMBIENT * LEGACY_AIR) / (SPOON_EXCHANGE + LEGACY_AIR))
    flow_pass = check_fresh_floor(waxes["Tenacious"])
    all_land_liquid = all_merge = True
    cooling_pass = SOLIDIFICATION_OFFSET == 10
    cooling_pass &= check_cooling_tail()
    cooling_pass &= check_above_cooling_tail()
    curve_pass = (LIMIT == number(THERMAL, "MaximumTemperatureLimit") == 100
                  and waxes["Tenacious"] == waxes["GlitterTenacious"]
                  and np.all(waxes["Tenacious"].viscosity(temperatures) > waxes["Runny"].viscosity(temperatures)))
    hot = (LIMIT * SPOON_EXCHANGE + AMBIENT * LEGACY_AIR) / (SPOON_EXCHANGE + LEGACY_AIR)
    print(f"Liquid contact: < {SUPPORT:.2f} mm for at least 0.1 s")
    for name, wax in waxes.items():
        melt, samples, travel80, travel100 = expected[name]
        print(f"{name}: melt/remelt {wax.melting:g} °C, freeze {wax.solid:g} °C, "
              f"μ80={wax.reference:g}, scale={wax.scale:g} °C")
        mu = wax.viscosity(temperatures)
        curve = (wax.melting == melt < hot and wax.viscosity(wax.solid) < CAP
                 and np.allclose(mu, samples, rtol=0, atol=0.0005)
                 and np.allclose(wax.viscosity(np.array([0, 300])), [0.94, 0.03]))
        print(f"05-1 curve: {'PASS' if curve else 'FAIL'} at {temperatures} °C: {mu}")
        curve_pass &= curve
        spoon_pass &= check_spoon_heating(wax.melting)
        flow_pass &= check_poured_travel(wax, INITIAL, travel80)
        flow_pass &= check_poured_travel(wax, LIMIT, travel100)
        for timed in (False, True):
            cooling_pass &= check_post_landing_cooling(wax, INITIAL, timed)
            cooling_pass &= check_post_landing_cooling(wax, hot, timed)
        cooling_pass &= check_cooling_times(wax.melting, wax.solid)

        # Match RunPour: keep 80°C where it provides at least 10°C above melt.
        # Otherwise use fully heated wax so the first drop is liquid at the second landing.
        start = INITIAL if INITIAL >= wax.melting + 10 else hot
        for substrate, tray_rate in (("SiliconeMat", SILICONE), ("Marble", MARBLE)):
            for offset in (0., 1.5, 3., 4.5):
                landing, nearest, duration = pour(wax, tray_rate, offset, start)
                liquid = bool(np.all(landing > wax.solid))
                all_land_liquid &= liquid
                all_merge &= duration >= 0.1
                print(f"{name} {start:.2f} °C {substrate} {offset:.1f} mm: "
                      f"{'PASS' if liquid and duration >= 0.1 else 'FAIL'} "
                      f"nearest={nearest:.3f} mm, contact={duration:.3f} s, landing={landing.mean(axis=1)} °C")
    old_travel = warm_travel(Wax(70, 0.60, 40))
    new_travel = warm_travel(waxes["Tenacious"])
    print(f"Tenacious 75→72°C travel after 16 mm/s kick (old → current μ curve, same damping): "
          f"{old_travel:.4f} → {new_travel:.4f} mm")
    passed = (spoon_pass and flow_pass and cooling_pass and curve_pass
              and all_land_liquid and all_merge and new_travel > old_travel > 0)
    print(f"05-1 CPU viscosity/flow check: {'PASS' if passed else 'FAIL'} "
          f"(spoon={spoon_pass}, poured travel={flow_pass}, cooling={cooling_pass}, curve={curve_pass}, "
          f"all drops landed liquid={all_land_liquid}, all merged={all_merge}, "
          f"longer warm travel={new_travel > old_travel})")
    balance_pass = check_balance(waxes, hot)
    wetting_pass = check_wetting_phase_split(waxes, hot)
    stirrer_pass = check_stirrer_grip_saturation()
    stirrer_fade_pass = check_stirrer_grip_density_fade()
    cooling_hold_pass = check_press_window_cooling_hold(waxes)
    mix_scale_pass = check_marble_mix_scale()
    floating_pass = check_floating_solid_support(waxes)
    long_support_pass = check_long_solid_support()
    gui_pass = check_gui_product_separation()
    connection_width_pass = check_forming_connection_width()
    return 0 if (passed and bubble_pass and balance_pass and wetting_pass and stirrer_pass
                 and stirrer_fade_pass and cooling_hold_pass and mix_scale_pass and floating_pass
                 and long_support_pass and gui_pass and connection_width_pass) else 1


if __name__ == "__main__":
    raise SystemExit(main())
