using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatCloud.Data.Migrations
{
    /// <summary>
    /// ThixClip's module comes from ThixClip's repository now (package ThixClip.CloudModule, MatDesign docs/PRODUCT-MODULES.md): its tables ClipEntry,
    /// ClipImage, ClipAccount and the sequence ClipRevision leave MatCloud's model. This migration changes ONLY the model snapshot and touches no
    /// table: the module's own first migration (ThixClip.Web, history clip."__EFMigrationsHistory"), which runs after MatCloud's, moves the tables with
    /// every row into its schema "clip" (ALTER … SET SCHEMA) and drops their foreign keys to "User". A generated DropTable here would lose every clip.
    /// Going back to an image before this one needs the tables moved back by hand (ALTER TABLE clip."…" SET SCHEMA public) first.
    /// </summary>
    public partial class ClipMovesToThixClip : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
        }
    }
}
