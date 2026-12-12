"""Run with Python 3 and NumPy from any directory.

CPU model of the liquid pour passes in WaxFluid.compute (all-pairs neighbors,
double precision). The head is inactive. Each fresh 12-particle drop starts
at the 75° spoon lip at 80°C, with the spoon held at the default limit. The second drop is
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
"""

from itertools import product
from math import cos, radians, sin
from pathlib import Path
import re

import numpy as np


ASSETS = Path(__file__).resolve().parents[1] / "Assets" / "WaxFluidPrototype"
THERMAL = (ASSETS / "WaxThermalModel.cs").read_text(encoding="utf-8")
FLUID = (ASSETS / "WaxFluidSimulation.cs").read_text(encoding="utf-8")
SHADER = (ASSETS / "WaxFluid.compute").read_text(encoding="utf-8")


def number(source, name):
    return float(re.search(rf"\b{name} = ([\d.]+)f?;", source)[1])


AMBIENT = number(THERMAL, "AmbientTemperature")
RUNNY_MELTING = number(THERMAL, "RunnyMeltingTemperature")
TENACIOUS_MELTING = number(THERMAL, "TenaciousMeltingTemperature")
SOLIDIFICATION_OFFSET = number(THERMAL, "SolidificationOffset")
TENACIOUS_SOLID = TENACIOUS_MELTING - SOLIDIFICATION_OFFSET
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
POURED_RETENTION = number(SHADER, "PouredHorizontalRetention")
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
    def __init__(self, scale, tray_rate, reference=TENACIOUS, solid=TENACIOUS_SOLID):
        self.scale = scale
        self.tray_rate = tray_rate
        self.reference = reference
        self.solid = solid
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

    def emit(self, offset, temperature=INITIAL):
        assert not self.contained.any(), "Previous wax must have cleared the spoon before moving it"
        self.origin[0] = LIFT + offset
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
        local = self.to_local(self.positions)
        tray = self.tray_rate * np.clip(1 - (self.positions[:, 1] - RADIUS) / SPACING, 0, 1)
        gap = local[:, 1] - spoon_floor(local[:, ::2])
        rate = BULK + (AIR - BULK) * self.exposure + tray
        self.temperatures = np.where(self.contained,
                                     spoon_exchange(self.temperatures, LIMIT, gap, STEP),
                                     AMBIENT + (self.temperatures - AMBIENT) * np.exp(-rate * STEP))
        liquid = self.temperatures > self.solid  # All probes cool monotonically once poured.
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

        mu = viscosity(self.temperatures, self.scale, self.reference)[:, None]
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
    consecutive = longest = 0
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
        wet = ~probe.contained & (probe.temperatures > probe.solid)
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


def warm_travel(scale, reference):
    probe = PourProbe(scale, 0, reference)
    probe.append([[0., 12., 0.]], 75, False, [[16., 0., 0.]])
    travel = 0
    while probe.temperatures[0] >= 72:
        travel = probe.positions[0, 0]
        probe.step()
    return travel


def check_poured_travel(scale, reference, solid, temperature, expected):
    # Same independent X and Z kicks as 05-1 CheckPouredTravel. Only the first
    # particle experiences the tray's additional tangential damping.
    probe = PourProbe(scale, MARBLE, reference, solid)
    probe.append([[0., RADIUS, 0.], [0., 8., 0.]], temperature, False, [[16., 0., 0.], [0., 0., 16.]])
    for _ in range(round(0.1 / STEP)):
        probe.step()
    travel = probe.positions[[0, 1], [0, 2]]
    passed = np.all(np.abs(travel - expected) < 0.001)
    mu = viscosity(temperature, scale, reference)
    drag = -np.log(POURED_RETENTION) * mu / (0.42 * STEP)
    print(f"05-1 poured travel at {temperature:g} °C: {'PASS' if passed else 'FAIL'} "
          f"initial free drag {drag:.2f}/s, marble/air at 0.1 s {travel} mm (expected {expected})")
    return passed


def check_post_landing_cooling(temperature, scale, reference, solid):
    probe = PourProbe(scale, MARBLE, reference, solid)
    probe.emit(0, temperature)
    for _ in range(round(1.5 / STEP)):
        probe.step()
        if np.any(~probe.contained & (probe.positions[:, 1] <= RADIUS + 0.001)):
            break
    else:
        print("05-1 marble cooling: FAIL (no landing)")
        return False

    # Start the clock at first contact, so flight time cannot mask premature freezing.
    # Allow for heat lost in flight before the fastest, fully exposed layer freezes.
    loss = np.log((temperature - AMBIENT) / (solid - AMBIENT))
    liquid_at = loss / (AIR + MARBLE) - 0.375
    step = round(liquid_at / STEP)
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
    passed = liquid == frozen == count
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

    seconds = freeze_steps(INITIAL, MARBLE) * STEP
    # Reference air + marble cooling is 0.30/s for every wax.
    expected = np.log((INITIAL - AMBIENT) / (solid - AMBIENT)) / 0.30
    solid_pass = abs(seconds - expected) <= 0.125
    print(f"05-2 single particle on marble: {'PASS' if solid_pass else 'FAIL'} "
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


def main():
    spoon_pass = True
    flow_pass = True
    cooling_pass = RUNNY_MELTING < TENACIOUS_MELTING and SOLIDIFICATION_OFFSET == 10
    # Long heating balances spoon input and ambient loss, as in the 25 s Unity check.
    hot = (LIMIT * SPOON_EXCHANGE + AMBIENT * LEGACY_AIR) / (SPOON_EXCHANGE + LEGACY_AIR)
    for name, melting, scale, reference in (
        ("Runny", RUNNY_MELTING, RUNNY_SCALE, RUNNY),
        ("Tenacious/GlitterTenacious", TENACIOUS_MELTING, TENACIOUS_SCALE, TENACIOUS),
    ):
        solid = melting - SOLIDIFICATION_OFFSET
        print(f"{name}: melt/remelt {melting:g} °C, freeze {solid:g} °C")
        spoon_pass &= check_spoon_heating(melting)
        runny = reference == RUNNY
        flow_pass &= check_poured_travel(scale, reference, solid, INITIAL,
                                         [0.373, 1.211] if runny else [0.317, 0.770])
        flow_pass &= check_poured_travel(scale, reference, solid, LIMIT,
                                         [0.397, 1.438] if runny else [0.338, 0.920])
        cooling_pass &= check_post_landing_cooling(INITIAL, scale, reference, solid)
        cooling_pass &= check_post_landing_cooling(hot, scale, reference, solid)
        cooling_pass &= check_cooling_times(melting, solid)
    # Keep the original viscosity samples independent of the phase thresholds.
    temperatures = np.array([LIMIT, 80., 74., 72.5, 60., 50.])
    new_mu = viscosity(temperatures, TENACIOUS_SCALE)
    runny_mu = viscosity(temperatures, RUNNY_SCALE, RUNNY)
    print(f"Temperature: {temperatures} °C")
    print(f"Tenacious/GlitterTenacious μ: {new_mu}")
    print(f"Runny μ: {runny_mu}")
    curve_pass = (LIMIT == number(THERMAL, "MaximumTemperatureLimit") == 100
                  and np.allclose(new_mu, [0.344, 0.480, 0.530, 0.544, 0.670, 0.791], rtol=0, atol=0.0005)
                  and np.allclose(runny_mu, [0.059, 0.160, 0.216, 0.233, 0.435, 0.717], rtol=0, atol=0.0005)
                  and np.all(new_mu > runny_mu) and np.all(new_mu < CAP)
                  and np.allclose(viscosity(np.array([0, 250]), TENACIOUS_SCALE), [0.94, 0.03]))
    old_travel = warm_travel(40, 0.60)
    new_travel = warm_travel(TENACIOUS_SCALE, TENACIOUS)
    print(f"Tenacious 75→72°C travel after 16 mm/s kick (old → current μ curve, same damping): "
          f"{old_travel:.4f} → {new_travel:.4f} mm")
    all_land_liquid = True
    all_merge = True
    print(f"Liquid contact: < {SUPPORT:.2f} mm for at least 0.1 s")
    for substrate, tray_rate in (("SiliconeMat", SILICONE), ("Marble", MARBLE)):
        for offset in (0., 1.5, 3., 4.5):
            landing, nearest, duration = pour(TENACIOUS_SCALE, tray_rate, offset)
            all_land_liquid &= bool(np.all(landing > TENACIOUS_SOLID))
            all_merge &= duration >= 0.1
            print(f"{substrate} {offset:.1f} mm: {'PASS' if duration >= 0.1 else 'FAIL'} "
                  f"nearest={nearest:.3f} mm, contact={duration:.3f} s, landing={landing.mean(axis=1)} °C")
    passed = (spoon_pass and flow_pass and cooling_pass and curve_pass
              and all_land_liquid and all_merge and new_travel > old_travel > 0)
    print(f"05-1 CPU viscosity/flow check: {'PASS' if passed else 'FAIL'} "
          f"(spoon={spoon_pass}, poured travel={flow_pass}, cooling={cooling_pass}, curve={curve_pass}, "
          f"all drops landed liquid={all_land_liquid}, all merged={all_merge}, "
          f"longer warm travel={new_travel > old_travel})")
    return 0 if passed else 1


if __name__ == "__main__":
    raise SystemExit(main())
