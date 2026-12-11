using System.Net.Sockets;

namespace Fleet.Gateway;

public class Worker(ILogger<Worker> logger) : BackgroundService
{
    private const string Host = "127.0.0.1";
    private const int Port = 5762;
    private readonly MAVLink.MavlinkParse _parser = new MAVLink.MavlinkParse();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var client = new TcpClient { NoDelay = true, ReceiveTimeout = 3000, SendTimeout = 3000 };
        await client.ConnectAsync(Host, Port, stoppingToken);
        logger.LogInformation("Connected to {Host}:{Port}", Host, Port);

        var stream = client.GetStream();
        var isTelemetryRequested = false;
        
        while (!stoppingToken.IsCancellationRequested)
        {
            var msg = _parser.ReadPacket(stream);
            
            if (msg is null)
                continue;

            switch (msg.data)
            {
                case MAVLink.mavlink_heartbeat_t hb:
                    LogHeartbeat(msg.sysid, hb);
                    
                    if (!isTelemetryRequested)
                    {
                        RequestTelemetry(stream, msg.sysid);
                        isTelemetryRequested = true;
                    }
                    break;

                case MAVLink.mavlink_global_position_int_t pos:
                    LogPosition(msg.sysid, pos);
                    break;
                
                case MAVLink.mavlink_sys_status_t status:
                    LogStatus(msg.sysid, status);
                    break;
                
                case MAVLink.mavlink_extended_sys_state_t state:
                    LogExtendedState(msg.sysid, state);
                    break;
                
                case MAVLink.mavlink_command_ack_t ack:
                    LogAnswer(msg.sysid, ack);
                    break;
            }
        }
    }

    private void LogStatus(byte droneId, MAVLink.mavlink_sys_status_t status)
    {
        logger.LogInformation("drone #{SysId}'s charge: {Battery}%", droneId, status.battery_remaining);
    }

    private void LogExtendedState(byte droneId, MAVLink.mavlink_extended_sys_state_t state)
    {
        var isOnGround = (MAVLink.MAV_LANDED_STATE)state.landed_state == MAVLink.MAV_LANDED_STATE.ON_GROUND;
        logger.LogInformation("drone #{SysId} on the ground: {IsOnGround}", droneId, isOnGround);
    }
    
    private void RequestTelemetry(NetworkStream stream, byte id)
    {
        var posReqFreq = HzToInterval(0.5f);
        var statusReq = HzToInterval(0.5f);
        
        var posRequest = CreatePacket(id, MAVLink.MAV_CMD.SET_MESSAGE_INTERVAL,(float)MAVLink.MAVLINK_MSG_ID.GLOBAL_POSITION_INT, posReqFreq);
        var statusRequest = CreatePacket(id, MAVLink.MAV_CMD.SET_MESSAGE_INTERVAL, (float)(MAVLink.MAVLINK_MSG_ID.SYS_STATUS), statusReq);
        var sysStateRequest = CreatePacket(id, MAVLink.MAV_CMD.SET_MESSAGE_INTERVAL, (float)(MAVLink.MAVLINK_MSG_ID.EXTENDED_SYS_STATE), statusReq);
        
        stream.Write(posRequest);
        stream.Write(statusRequest);
        stream.Write(sysStateRequest);
    }

    private byte[] CreatePacket(byte droneId, MAVLink.MAV_CMD command, float param1, float param2 )
    {
        var cmd = new MAVLink.mavlink_command_long_t
        {
            target_system = droneId,
            target_component = 1, //autopilot executes this command
            command = (ushort)command,
            param1 = param1,
            param2 = param2
        };

        return _parser.GenerateMAVLinkPacket20(MAVLink.MAVLINK_MSG_ID.COMMAND_LONG, cmd);
    }

    private void LogAnswer(byte sysId, MAVLink.mavlink_command_ack_t ack)
    {
        var inProgress = (MAVLink.MAV_RESULT)ack.result == MAVLink.MAV_RESULT.IN_PROGRESS;
        
        if (inProgress)
        {
            logger.LogInformation("{SysId}'s {Command} still in progress {Progress}%",
                sysId, (MAVLink.MAV_CMD)ack.command, ack.progress);
        }
        else
        {
            logger.LogInformation("drone #{SysId} said command {Command} is {Result}",
                sysId, (MAVLink.MAV_CMD)ack.command, (MAVLink.MAV_RESULT)ack.result);
        }
    }
    
    private void LogHeartbeat(byte sysId, MAVLink.mavlink_heartbeat_t hb)
    {
        var armed = (hb.base_mode & (byte)MAVLink.MAV_MODE_FLAG.SAFETY_ARMED) != 0;

        logger.LogInformation("drone #{SysId} HEARTBEAT mode {Mode}, armed {Armed}",
            sysId, (MAVLink.COPTER_MODE)hb.custom_mode, armed);
    }

    private void LogPosition(byte sysId, MAVLink.mavlink_global_position_int_t pos)
    {
        var latitude = pos.lat / 1e7;
        var longitude = pos.lon / 1e7;
        var altitude = pos.alt / 1e3;
        
        logger.LogInformation("{SysId}: latitude: {Lat}, longitude: {Lon}, altitude: {Alt}", sysId, latitude, longitude, altitude);
    }

    private float HzToInterval(float hz)
    {
        return 1_000_000f / hz;
    }
}