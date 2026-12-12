using System;
using UnityEngine;

namespace PerkeleRim.Game
{
    // The build's hold on the Satsuma's body (SatsumaParts.HoldUp): Step runs every physics step, before the step, and keeps
    // the body kinematic, upright and where the build wants it, whatever the build's coroutine is doing. A component on
    // the car so it runs in FixedUpdate (an Update re-hold let MSC's own Assemble drop the car for a step) and goes with it.
    public sealed class BuildHold : MonoBehaviour
    {
        public Action Step;

        void FixedUpdate()
        {
            var step = Step;
            if (step != null) step();
        }
    }
}
