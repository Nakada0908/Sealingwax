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
time for an unexposed core and compare 05-3 single-particle contact times.
The spoon heating check holds particles at three fixed heights to isolate heat
transfer. The Unity spoon check covers the moving, gradually emitted batch.
11-1 also checks the low rim and the time/temperature limits on fresh-pour slip.
14 checks emission rates. Pass --bubble-traces DIR to replay the 5,000-particle
CPU model's 0.csv, 4.csv and 10.csv candidate logs from bubble-count-14-cpu.zip.
"""

import argparse
import csv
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


AMBIENT = number(THERMAL, "AmbientTemperature")
SOLIDIFICATION_OFFSET = number(THERMAL, "SolidificationOffset")
AIR = number(THERMAL, "DefaultAirCooling")
BULK = number(THERMAL, "DefaultBulkCooling")
MARBLE = number(THERMAL, "DefaultMarbleExchange")
SILICONE = number(THERMAL, "DefaultSiliconeMatExchange")
INITIAL = number(THERMAL, "InitialWaxTemperature")
LIMIT = number(THERMAL, "DefaultTemperatureLimit")
LEGACY_AIR = number(THERMAL, "LegacyAirExchange")
SPOON_EXCHANGE = number(THERMAL, "SpoonExchange")
FLOOR = number(THERMAL, "MinimumViscosity")
CAP = number(THERMAL, "MaximumViscosity")
REFERENCE_TEMPERATURE = number(THERMAL, "ReferenceTemperature")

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
POURED_RETENTION = number(SHADER, "PouredHorizontalRetention")
FRESH_SECONDS = number(SHADER, "FreshPourSeconds")
FRESH_RETENTION = number(SHADER, "FreshFloorRetention")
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


def spoon_exchange(temperature, spoon_temperature, gap, seconds):
    spoon_temperature = min(spoon_temperature, LIMIT)
    contact = np.where(spoon_temperature > temperature, 1., np.clip(1 - gap / CONTACT, 0, 1))
    rate = LEGACY_AIR + SPOON_EXCHANGE * contact
    target = AMBIENT + (spoon_temperature - AMBIENT) * SPOON_EXCHANGE * contact / rate
    return np.minimum(LIMIT, target + (temperature - target) * np.exp(-rate * seconds))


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


def spoon_normal(xz):
    slope = 2 * CURVATURE * xz
    slope *= 1 + 2 * RADIUS * CURVATURE / np.sqrt(1 + np.sum(slope*slope, axis=1, keepdims=True))
    normal = np.column_stack((-slope[:, 0], np.ones(len(xz)), -slope[:, 1]))
    return normal / np.linalg.norm(normal, axis=1, keepdims=True)


def smoothstep(low, high, value):
    t = np.clip((value - low) / (high - low), 0, 1)
    return t*t*(3 - 2*t)


class PourProbe:
    def __init__(self, wax, tray_rate):
        self.wax = wax
        self.tray_rate = tray_rate
        self.positions = np.empty((0, 3))
        self.velocities = np.empty((0, 3))
        self.temperatures = np.empty(0)
        self.contained = np.empty(0, dtype=bool)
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

    def step(self):
        was_contained = self.contained.copy()
        local = self.to_local(self.positions)
        tray = self.tray_rate * np.clip(1 - (self.positions[:, 1] - RADIUS) / SPACING, 0, 1)
        gap = local[:, 1] - spoon_floor(local[:, ::2])
        rate = BULK + (AIR - BULK) * self.exposure + tray
        self.temperatures = np.where(self.contained,
                                     spoon_exchange(self.temperatures, LIMIT, gap, STEP),
                                     AMBIENT + (self.temperatures - AMBIENT) * np.exp(-rate * STEP))
        liquid = self.temperatures > self.wax.solid  # All probes cool monotonically once poured.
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
            correction[:, ::2] += 0.06 * ((wetting * weight)[:, :, None] * offset[:, :, ::2]).sum(axis=1)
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
        # Start on crossing, including crossings in a density correction pass.
        self.remaining = np.where(was_contained & ~self.contained, FRESH_SECONDS, np.maximum(0, self.remaining - STEP))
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


def pour(wax, tray_rate, offset, temperature):
    probe = PourProbe(wax, tray_rate)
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
        wet = ~probe.contained & (probe.temperatures > wax.solid)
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
        probe = PourProbe(wax, MARBLE)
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


def check_post_landing_cooling(wax, temperature):
    solid = wax.solid
    probe = PourProbe(wax, MARBLE)
    probe.emit(0, temperature)
    for _ in range(round(1.5 / STEP)):
        probe.step()
        if np.any(~probe.contained & (probe.positions[:, 1] <= RADIUS + 0.001)):
            break
    else:
        print("05-1 marble cooling: FAIL (no landing)")
        return False

    # Start the clock at first contact, so flight time cannot mask premature freezing.
    # Use the coldest landing temperature instead of a fixed flight allowance:
    # the most viscous drops take longer to fall. Sample just before the earliest
    # possible freeze with full air exposure and continuous marble contact.
    loss = np.log((temperature - AMBIENT) / (solid - AMBIENT))
    landing_loss = np.log((probe.temperatures.min() - AMBIENT) / (solid - AMBIENT))
    step = int(np.ceil(landing_loss / (AIR + MARBLE) / STEP)) - 1
    liquid_at = step * STEP
    for _ in range(step):
        probe.step()
    liquid = np.count_nonzero(probe.temperatures > solid)
    mean = probe.temperatures.mean()
    count = len(probe.temperatures)
    # Depending on how the drop spreads, even tray particles can be shielded.
    # Use the least exposed particle in the settled drop for the last freeze time.
    slowest = BULK + (AIR - BULK) * probe.exposure.min() + MARBLE
    solid_by = loss / slowest + 0.125
    while step < round(solid_by / STEP) and np.any(probe.temperatures > solid):
        probe.step()
        step += 1
    frozen = np.count_nonzero(probe.temperatures <= solid)
    passed = liquid_at > 0 and liquid == frozen == count
    print(f"05-1 marble cooling from {temperature:.2f} °C: {'PASS' if passed else 'FAIL'} "
          f"{liquid_at:.3f} s after landing: {liquid}/{count} liquid at mean {mean:.2f} °C, "
          f"{step * STEP:.3f} s: {frozen}/{count} solid (limit {solid_by:.3f} s)")
    return passed


def check_cooling_times(melting, solid):
    # Compare fixed, contact-free layers at the same initial temperature.
    surface_seconds = np.log((INITIAL - AMBIENT) / (solid - AMBIENT)) / AIR
    core = AMBIENT + (INITIAL - AMBIENT) * np.exp(-BULK * surface_seconds)
    # With room-temperature contacts and no heat source, bulk alone gives the
    # slowest possible cooling. Runny takes 15.69 s of the 40 s timeout from 100°C.
    max_seconds = np.log((LIMIT - AMBIENT) / (solid - AMBIENT)) / BULK
    # The core is cooling from liquid, so it can still flow below the melting point.
    passed = np.isclose(AIR - BULK, 0.08) and core > solid and max_seconds <= 16
    print(f"05-1 layers: {'PASS' if passed else 'FAIL'} surface freezes at {surface_seconds:.2f} s, "
          f"core then {core:.2f} °C, "
          f"{LIMIT:g}→{solid:g} °C bulk bound: {max_seconds:.2f} s")

    # One exposed particle stays on the tray, clear of the head. Exposure is zero
    # for the first step only. The short press already consumes part of this time.
    def freeze_steps(temperature, tray):
        loss = np.log((temperature - AMBIENT) / (solid - AMBIENT))
        return np.ceil((loss / STEP + AIR - BULK) / (AIR + tray))

    for substrate, tray, rate in (("marble", MARBLE, 0.30), ("silicone", SILICONE, 0.24)):
        seconds = freeze_steps(INITIAL, tray) * STEP
        expected = np.log((INITIAL - AMBIENT) / (solid - AMBIENT)) / rate
        solid_pass = abs(seconds - expected) <= 0.125
        print(f"05-2 single particle on {substrate}: {'PASS' if solid_pass else 'FAIL'} "
              f"{INITIAL:g}→{solid:g} °C in {seconds:.3f} s")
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--bubble-traces", type=Path, help="directory of pre-14 CPU candidate CSV files")
    bubble_pass = check_bubble_counts(parser.parse_args().bubble_traces)
    # Independent regression samples: melt, μ(T), then marble/air travel at 80°C and 100°C.
    temperatures = np.array([100., 80., 74., 72.5, 60., 50.])
    tenacious = (70, [0.344, 0.480, 0.530, 0.544, 0.670, 0.791], [0.317, 0.770], [0.338, 0.920])
    expected = {
        "Runny": (60, [0.059, 0.160, 0.216, 0.233, 0.435, 0.717], [0.373, 1.211], [0.397, 1.438]),
        "Tenacious": tenacious,
        "GlitterTenacious": tenacious,
        "Sunflower": (77, [0.430, 0.600, 0.663, 0.680, 0.837, 0.940], [0.301, 0.670], [0.324, 0.820]),
        "GlueGun": (82, [0.502, 0.700, 0.774, 0.793, 0.940, 0.940], [0.289, 0.603], [0.313, 0.750]),
        "Transparent": (65, [0.231, 0.360, 0.411, 0.425, 0.561, 0.701], [0.335, 0.900], [0.358, 1.085]),
    }
    waxes = wax_parameters()
    if waxes.keys() != expected.keys():
        raise ValueError(f"Missing waxes or test cases: {waxes.keys() ^ expected.keys()}")
    spoon_pass = check_spoon_pose()
    flow_pass = check_fresh_floor(waxes["Tenacious"])
    all_land_liquid = all_merge = True
    cooling_pass = SOLIDIFICATION_OFFSET == 10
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
        cooling_pass &= check_post_landing_cooling(wax, INITIAL)
        cooling_pass &= check_post_landing_cooling(wax, hot)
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
    return 0 if passed and bubble_pass else 1


if __name__ == "__main__":
    raise SystemExit(main())
