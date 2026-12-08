using SPTarkov.Server.Core.Migration;

namespace SPTarkov.Server.Core.Extensions;

public static class ProfileMigratorExtensions
{
    /// <summary>
    /// Sorts the profile migrations in dependency order, ensuring that each migration appears
    /// after all of its prerequisite migrations.
    /// </summary>
    /// <param name="profileMigrations">The collection of profile migrations to sort.</param>
    /// <returns>A topologically sorted list of migrations.</returns>
    public static IEnumerable<IProfileMigration> Sort(this IEnumerable<IProfileMigration> profileMigrations)
    {
        return profileMigrations.SortByPrerequisites(migration => migration.PrerequisiteMigrations);
    }
}
