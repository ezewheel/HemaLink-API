using Infrastructure;
using Microsoft.AspNetCore.Mvc;

namespace WebAPI.Controllers
{
    [Route("api/[controller]")]
    [ApiController]
    public class HealthController : ControllerBase
    {
        private readonly DonationsDbContext _dbContext;

        public HealthController(DonationsDbContext dbContext)
        {
            _dbContext = dbContext;
        }

        [HttpGet]
        public async Task<IActionResult> Get()
        {
            bool databaseReachable;
            try
            {
                databaseReachable = await _dbContext.Database.CanConnectAsync();
            }
            catch (Exception)
            {
                databaseReachable = false;
            }

            if (!databaseReachable)
            {
                return StatusCode(StatusCodes.Status503ServiceUnavailable,
                    new { status = "Unhealthy", database = "Unreachable", timestamp = DateTime.UtcNow });
            }

            return Ok(new { status = "Healthy", database = "Reachable", timestamp = DateTime.UtcNow });
        }
    }
}
