using System.Text.Json.Nodes;

namespace HomeEnergy.IntegrationTests.Api;

/// <summary>Las variables de .env / entorno (MQTT_*, SQL_*) tienen la prioridad más baja: appsettings no debe ocultarlas.</summary>
public sealed class ConfiguracionTests
{
    [Theory]
    [InlineData("appsettings.json")]
    [InlineData("appsettings.Development.json")]
    public void Appsettings_no_define_claves_que_vienen_de_variables_de_entorno(string archivo)
    {
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoPaths.Root, "backend", "src", "HomeEnergy.Api", archivo)))!;

        foreach (var clave in HomeEnergy.Api.Configuration.LocalEnvironment.ClavesMapeadas)
        {
            JsonNode? nodo = json;
            foreach (var parte in clave.Split(':'))
                nodo = nodo?[parte];
            Assert.True(nodo is null, $"{archivo} define '{clave}', que ocultaría la variable de entorno equivalente.");
        }
    }
}
