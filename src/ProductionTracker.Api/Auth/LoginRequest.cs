namespace ProductionTracker.Api.Auth;

// /login ucuna gönderilen JSON: { "username": "...", "password": "..." }
public record LoginRequest(string Username, string Password);
