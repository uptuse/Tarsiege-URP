using NUnit.Framework;
using UnityEngine;

namespace Tarsiege.Tests
{
    public class GlueViewTiltTests
    {
        [TestCase(1f, 0f, 0f)]
        [TestCase(-1f, 0f, 0f)]
        [TestCase(0f, -1f, 0f)]
        [TestCase(0f, 0f, 1f)]
        public void TargetFor_ExtremeSurfaceNeverExceedsComfortCap(float x, float y, float z)
        {
            Quaternion target = GlueViewTilt.TargetFor(new Vector3(x, y, z));
            Assert.LessOrEqual(
                Quaternion.Angle(Quaternion.identity, target),
                GlueViewTilt.MaxTiltDegrees + 0.001f,
                "walls and ceilings may cue the surface but must never rotate or invert the view");
        }

        [Test]
        public void TargetFor_WorldUpIsIdentity()
        {
            Assert.AreEqual(Quaternion.identity, GlueViewTilt.TargetFor(Vector3.up));
        }
    }
}
