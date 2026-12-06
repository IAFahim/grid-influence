# Gi.Columns

Gi.Columns provides Gi's engine-neutral profile validation, world building, column passes,
and recording tools for .NET Standard 2.1 and .NET 10. Its types are in the `Gi.Entities` namespace.

The sources live in `unity/com.gi.entities/Runtime/Columns` so Unity can compile them directly
for Burst systems and jobs. Other engines can add a project reference to `src/Gi.Columns/Gi.Columns.csproj`
from this repository and use the same types without Unity dependencies.
