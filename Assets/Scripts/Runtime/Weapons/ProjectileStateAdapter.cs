using System;
using Tarsiege.Simulation;

namespace Tarsiege
{
    /// <summary>
    /// C5 milestone 5. Pure delegation onto <see cref="ProjectileState"/> and its codec —
    /// the shape C3 established for every other component, so a projectile's capture is
    /// read and written by the same machinery as an avatar's.
    ///
    /// <para><b>It is NOT part of <c>AvatarStateAdapterSet</c>, and that is the point.</b>
    /// A projectile is not an avatar: it is a spawned entity with a lifetime measured in
    /// ticks, so it has no fixed slot in a sealed per-avatar layout. Its identity is
    /// captured by its SHOOTER (<c>PackControllerState.ProjectileEntities</c>) and its
    /// flight state is captured through this adapter, per instance. Building the
    /// per-spawned-entity capture host that walks them is B2/D's rollback work; this
    /// adapter is the contract that work will compose, and it is exercised today by the
    /// capture/restore round-trip tests rather than left as an untested promise.</para>
    /// </summary>
    public sealed class ProjectileStateAdapter : IComponentStateAdapter
    {
        public static readonly ComponentTypeId StableComponentType = new ComponentTypeId(8);

        readonly Projectile _projectile;

        public ProjectileStateAdapter(Projectile projectile) =>
            _projectile = projectile != null
                ? projectile
                : throw new ArgumentNullException(nameof(projectile));

        public ComponentTypeId ComponentType => StableComponentType;
        public ushort SchemaVersion => ProjectileState.CurrentSchemaVersion;

        public byte[] Capture() =>
            ProjectileStateCodec.Serialize(_projectile.CaptureSimulationState());

        public void Restore(ReadOnlySpan<byte> state) =>
            _projectile.RestoreSimulationState(ProjectileStateCodec.Deserialize(state));

        public void AppendExactState(ref StateHashBuilder builder)
        {
            ProjectileState state = _projectile.CaptureSimulationState();
            state.AppendExact(ref builder);
        }

        public void AppendDiagnosticState(ref StateHashBuilder builder)
        {
            ProjectileState state = _projectile.CaptureSimulationState();
            state.AppendDiagnostic(ref builder);
        }

        public StateValidationResult Validate() =>
            _projectile.CaptureSimulationState().Validate();
    }
}
