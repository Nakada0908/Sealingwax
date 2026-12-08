#if UNITY_EDITOR
using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // Common check mechanics only; trial-specific conservation formulas remain at each call site.
    internal static class WaxCheckHelpers
    {
        internal static void Require(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        internal static Vector4[] Positions(WaxFluidSimulation fluid)
        {
            var data = new Vector4[fluid.Count];
            fluid.Positions.GetData(data, 0, 0, data.Length);
            return data;
        }

        internal static void SameAll(Vector4[] expected, Vector4[] actual, string message)
        {
            Require(expected.Length == actual.Length, message);
            for (int i = 0; i < expected.Length; i++) Same(expected[i], actual[i], message);
        }

        internal static void Same(Vector4 expected, Vector4 actual, string message)
        {
            // Vector4.operator== の近似比較に頼らず、固定粒子は全成分が完全に同じことを要求する。
            Require(expected.Equals(actual), message);
        }
    }
}
#endif
