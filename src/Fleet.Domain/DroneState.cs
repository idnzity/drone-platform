namespace Fleet.Domain;

public record DroneState(FleetId Id, GeoState GeoState, BatteryState BatteryState, FlightState FlightState);
