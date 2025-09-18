using Dapper;
using Microsoft.AspNetCore.Mvc;
using MySqlConnector;
using Newtonsoft.Json;
using performance_cache.Model;
using StackExchange.Redis;

namespace performance_cache.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class VehicleController : ControllerBase
    {
        private const string key = "get-vehicles"; // Mudando para 'get-vehicles' para refletir que estamos lidando com veículos
        private const string redisConnection = "localhost:6379";
        private const string connectionString = "Server=localhost;database=fiap;User=root;Password=123";

        // Método GET para obter todos os veículos com cache
        [HttpGet]
        public async Task<IActionResult> Get()
        {
            var redis = ConnectionMultiplexer.Connect(redisConnection);
            IDatabase db = redis.GetDatabase();
            await db.KeyExpireAsync(key, TimeSpan.FromSeconds(20)); // Configura a expiração do cache
            string vehicleValue = await db.StringGetAsync(key);

            if (!string.IsNullOrEmpty(vehicleValue))
            {
                return Ok(vehicleValue); // Retorna o cache se existir
            }

            // Se não existir no cache, consulta o banco de dados
            using var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync();
            string sql = "SELECT id, brand, model, year, plate FROM vehicles;";
            var vehicles = await connection.QueryAsync<Vehicle>(sql);
            var vehiclesJson = JsonConvert.SerializeObject(vehicles);
            await db.StringSetAsync(key, vehiclesJson); // Armazena os dados no cache Redis

            return Ok(vehicles); // Retorna os veículos do banco
        }

        // Método POST para adicionar um novo veículo
        [HttpPost]
        public async Task<IActionResult> Post([FromBody] Vehicle vehicle)
        {
            if (vehicle == null)
                return BadRequest("Dados inválidos");

            using var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync();

            string sql = @"
                INSERT INTO vehicles (brand, model, year, plate)
                VALUES (@Brand, @Model, @Year, @Plate);
                SELECT LAST_INSERT_ID();"; // Retorna o ID do veículo inserido

            var newId = await connection.QuerySingleAsync<int>(sql, vehicle);
            vehicle.Id = newId;

            // Invalida o cache após inserir o novo veículo
            await InvalidateCache();

            return CreatedAtAction(nameof(Get), new { id = newId }, vehicle);
        }

        // Método PUT para atualizar os dados de um veículo
        [HttpPut("{id}")]
        public async Task<IActionResult> Put(int id, [FromBody] Vehicle vehicle)
        {
            if (vehicle == null)
                return BadRequest("Veículo inválido");

            using var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync();

            string sql = @"
                UPDATE vehicles
                SET brand = @Brand, model = @Model, year = @Year, plate = @Plate
                WHERE id = @Id;";

            vehicle.Id = id;
            var rowsAffected = await connection.ExecuteAsync(sql, vehicle);

            if (rowsAffected == 0)
                return NotFound("Veículo não encontrado");

            // Invalida o cache após atualizar o veículo
            await InvalidateCache();

            return NoContent();
        }

        // Método DELETE para remover um veículo
        [HttpDelete("{id}")]
        public async Task<IActionResult> Delete(int id)
        {
            if (id == 0)
                return BadRequest("Identificador não informado");

            using var connection = new MySqlConnection(connectionString);
            await connection.OpenAsync();

            string sql = "DELETE FROM vehicles WHERE id = @id;";
            var rowsAffected = await connection.ExecuteAsync(sql, new { id });

            if (rowsAffected == 0)
                return NotFound("Veículo não encontrado");

            // Invalida o cache após excluir o veículo
            await InvalidateCache();

            return NoContent();
        }

        // Método auxiliar para invalidar o cache
        private async Task InvalidateCache()
        {
            var redis = ConnectionMultiplexer.Connect(redisConnection);
            IDatabase db = redis.GetDatabase();

            await db.KeyDeleteAsync(key); // Apaga o cache no Redis
        }
    }
}
