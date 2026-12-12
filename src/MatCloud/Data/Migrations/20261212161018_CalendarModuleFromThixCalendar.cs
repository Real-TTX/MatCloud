using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MatCloud.Data.Migrations
{
    /// <summary>
    /// The module Calendar comes from ThixCalendar's repository now (package ThixCalendar.CloudModule, MatDesign docs/PRODUCT-MODULES.md): its table
    /// "CalendarConnection" leaves MatCloud's model – and ONLY the model (the snapshot). Up and Down are empty on purpose: the table and its rows stay
    /// where they are, and ThixCalendar's own migration (ThixCalendar.Web TakeOverFromMatCloud, run right after MatCloud's by
    /// ModuleHost.MigrateModulesAsync) moves them into its schema calendar. A DropTable here would lose every kept sign-in.
    /// </summary>
    public partial class CalendarModuleFromThixCalendar : Migration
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
