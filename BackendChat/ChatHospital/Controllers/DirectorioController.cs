using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ChatHospital.Services;

[Authorize]
[ApiController]
[Route("api/[controller]")]
public class DirectorioController : ControllerBase
{
    private readonly AdService _ad;

    public DirectorioController(AdService ad)
    {
        _ad = ad;
    }

    // Devuelve mi usuario, mi nombre real y a qué grupo/servicio del hospital pertenezco
    [HttpGet("mi-perfil")]
    public IActionResult MiPerfil()
    {
        var perfil = _ad.ObtenerPerfilUsuario(User.Identity!.Name!);
        return Ok(perfil);
    }

    // Devuelve todos los servicios (grupos AD) del hospital
    [HttpGet("servicios")]
    public IActionResult ListarServicios()
    {
        return Ok(_ad.ObtenerServiciosHospital());
    }

    // Devuelve los usuarios que pertenecen a un servicio en particular
    [HttpGet("servicios/{codigo}/usuarios")]
    public IActionResult UsuariosDeServicio(string codigo)
    {
        return Ok(_ad.ObtenerUsuariosDeServicio(codigo));
    }

    // Busca personas en Active Directory por nombre o usuario
[HttpGet("buscar-usuarios")]
public IActionResult BuscarUsuarios([FromQuery] string q)
{
    return Ok(_ad.BuscarUsuarios(q));
}
}