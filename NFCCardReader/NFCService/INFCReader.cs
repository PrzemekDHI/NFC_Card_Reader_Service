namespace NFC_Card_Reader_Service.NFCService
{
    public interface INFCReader
    {
        string Data { get; }
        bool IsConnected { get; set; }

        event EventHandler? AlarmsChanged;
        event EventHandler? ConnectionChanged;
        event EventHandler? DataChanged;

        void Activate();
        void Deactivate();

        bool SetRedLedState(bool ledOn);
        bool SetLedState(bool redLedOn, bool greenLedOn, bool redLedBlinking, bool greenLedBlinking, byte t1Duration, byte t2Duration, byte blinkingCount);
        bool SetPermaLedState(bool redLedOn, bool greenLedOn);
    }
}