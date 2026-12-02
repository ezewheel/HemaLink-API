namespace Infrastructure.DemoData
{
    // Registro de cada carga de datos demo; DemoDataSeeder lo usa para saber cuándo regenerarlos.
    public class DemoDataSeed
    {
        public int Id { get; set; }
        public DateTime SeededAt { get; set; }
    }
}
