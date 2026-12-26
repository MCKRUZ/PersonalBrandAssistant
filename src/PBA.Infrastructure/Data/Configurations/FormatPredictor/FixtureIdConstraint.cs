using PBA.Domain.Enums;

namespace PBA.Infrastructure.Data.Configurations.FormatPredictor;

// Synthetic test rows must carry a FIXTURE_ channel ID, so fixture data can never pass for collected data.
// left(...) = 'FIXTURE_' rather than LIKE 'FIXTURE_%': in LIKE, '_' matches any character, so 'FIXTUREX'
// would slip through. Both fixture values (the study's and the owner's, slice 8) come from the enum, so renumbering it shows in the migration diff.
internal static class FixtureIdConstraint
{
    public static string Sql(string column) =>
        $"\"Source\" NOT IN ({(int)DataSource.Fixture}, {(int)DataSource.OwnerFixture}) OR left(\"{column}\", 8) = 'FIXTURE_'";
}
