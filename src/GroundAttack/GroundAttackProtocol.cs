using System.IO;
using DnoCoop.Core;

namespace DnoCoop.Core
{
    public static class GroundAttackProtocol
    {
        public static void Validate(CommandEnvelope command)
        {
            if (command == null) return;
            if ((int)command.Operation == 30 && (command.Mode != CommandMode.Replace ||
                command.DirectionX != 0f || command.DirectionZ != 0f || command.Target != 0))
                throw new InvalidDataException("Ground attack requires an immediate explicit point");
        }
    }
}
