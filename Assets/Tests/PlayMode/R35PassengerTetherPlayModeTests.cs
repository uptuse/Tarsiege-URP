using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Tarsiege.Tests
{
    public sealed class R35PassengerTetherPlayModeTests
    {
        GameObject _vehicle;
        GameObject _player;

        [TearDown]
        public void TearDown()
        {
            if (_player != null) Object.DestroyImmediate(_player);
            if (_vehicle != null) Object.DestroyImmediate(_vehicle);
        }

        [UnityTest]
        public IEnumerator PassengerStaysVisibleAndJetIntentBreaksTether()
        {
            var prefab = Resources.Load<GameObject>(
                TarsiegePaths.VehiclePrefabDir + "Vehicle_R35");
            Assert.That(prefab, Is.Not.Null);
            _vehicle = Object.Instantiate(prefab, new Vector3(7000f, 50f, 7000f),
                Quaternion.identity);
            var vehicleBody = _vehicle.GetComponent<Rigidbody>();
            vehicleBody.isKinematic = true;

            VehicleSeat passenger = null;
            foreach (VehicleSeat seat in _vehicle.GetComponentsInChildren<VehicleSeat>(true))
                if (seat.role == SeatRole.Passenger) { passenger = seat; break; }
            Assert.That(passenger, Is.Not.Null);

            _player = new GameObject("TetherTestPlayer");
            _player.AddComponent<CharacterController>();
            var relay = _player.AddComponent<PlayerInputRelay>();
            var motor = _player.AddComponent<PlayerMotor>();
            var avatar = _player.AddComponent<PlayerAvatar>();

            passenger.Interact(_player);
            Assert.That(passenger.Occupant, Is.SameAs(avatar));
            Assert.That(avatar.IsTetheredPassenger, Is.True);
            Assert.That(avatar.VehicleCameraActive, Is.False);
            Assert.That(motor.enabled, Is.True, "tethered passengers retain locomotion");
            Assert.That(_player.GetComponent<CharacterController>().enabled, Is.True);

            // PlayerInputRelay owns device state through private setters. Driving the
            // auto-property backing field isolates the semantic under test: a held jet
            // intent reaches VehicleSeat.Update and must snap/release the cargo cord.
            FieldInfo held = typeof(PlayerInputRelay).GetField(
                "<SpaceHeld>k__BackingField",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(held, Is.Not.Null);
            held.SetValue(relay, true);

            yield return null;

            Assert.That(passenger.IsOccupied, Is.False);
            Assert.That(avatar.InVehicle, Is.False);
            Assert.That(avatar.CurrentSeat, Is.Null);
            Assert.That(motor.enabled, Is.True,
                "after the cord breaks, normal flight control is live");
        }
    }
}
