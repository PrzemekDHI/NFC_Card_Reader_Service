using PCSC;
using PCSC.Iso7816;
using PCSC.Monitoring;

namespace NFC_Card_Reader_Service.NFCService
{
    //Wymagane pakiety Nuget: 
    //PCSC
    public partial class NFCReader : INFCReader
    {
        public event EventHandler? DataChanged;
        public event EventHandler? ConnectionChanged;
        public event EventHandler? AlarmsChanged;

        public bool IsConnected { get; set; } = false;
        public string Data { get; private set; } = "";

        private bool _start;
        private bool _isActive;

        private SCardContext? _cardContext;
        private SCardMonitor? _monitor;
        private readonly List<SCardMonitor> _monitorList = [];
        private string[]? _readernames = null;
        private ISCardContext? _ctx = null;

        public NFCReader()
        {
            ;
        }

        ~NFCReader()
        {
            _start = false;
        }

        public void Activate()
        {
            if (_isActive) return;

            _start = true;
            _isActive = true;
            Connect();
        }

        public void Deactivate()
        {
            if (!_isActive) return;

            _isActive = false;
            _start = false;
            _monitor?.Dispose();
            OnConnectionChanged(true);
        }

        private void Connect()
        {
            _ = Task.Run(() =>
              {
                  while (_start && !IsConnected)
                  {
                      bool isConnected = InitializeReaders();
                      OnConnectionChanged(isConnected);
                      Task.Delay(3000).Wait();
                  }
              });
        }

        private bool VerifyReaderConnection(string readerName)
        {
            try
            {
                using var rfidReader = new SCardReader(_ctx);
                SCardError sc = rfidReader.Connect(readerName, SCardShareMode.Shared, SCardProtocol.Any);
                if (sc == SCardError.Success)
                {
                    rfidReader.Disconnect(SCardReaderDisposition.Reset);
                    return true;
                }
            }
            catch (Exception)
            {
                return false;
            }
            return false;
        }

        private bool InitializeReaders()
        {
            try
            {
                IContextFactory ctxF = ContextFactory.Instance;
                _ctx = ctxF.Establish(SCardScope.System);
                _readernames = _ctx.GetReaders();

                if (_readernames != null && _readernames.Length > 0)
                {
                    _cardContext = new SCardContext();
                    _cardContext.Establish(SCardScope.System);

                    _monitorList.Clear();
                    foreach (string item in _readernames)
                    {
                        if (!VerifyReaderConnection(item))
                        {
                            continue;
                        }

                        _monitor = new SCardMonitor(ctxF, SCardScope.System);

                        //_monitor.MonitorException += Monitor_MonitorException;
                        _monitor.CardInserted += CardInserted;
                        //monitor.CardRemoved += CardRemoved;
                        _monitor.Start(item);
                        _monitorList.Add(_monitor);
                    }

                    return _monitorList.Count > 0;
                }
            }
            catch (PCSC.Exceptions.NoServiceException)
            {
                Task.Delay(1000).Wait();
                //Log.Error(ex, "InitializeReaders");
                return false;
            }
            catch (Exception ex)
            {
                Task.Delay(1000).Wait();
                return false;
            }

            return false;
        }

        //private void Monitor_MonitorException(object sender, PCSC.Exceptions.PCSCException exception)
        //{
        //    OnConnectionChanged(false);
        //    Connect();
        //}

        private bool ReadCard()
        {
            try
            {
                if (_readernames == null || _readernames.Length < 1)
                {
                    return false;
                }
                foreach (string readerName in _readernames)
                {
                    using SCardReader rfidReader = new(_ctx);
                    SCardError sc = rfidReader.Connect(readerName, SCardShareMode.Shared, SCardProtocol.Any);
                    if (sc != SCardError.Success)
                    {
                        continue;
                    }

                    CommandApdu apdu = new(IsoCase.Case2Short, rfidReader.ActiveProtocol)
                    {
                        CLA = 0xFF,
                        Instruction = InstructionCode.GetData,
                        P1 = 0x00,
                        P2 = 0x00,
                        Le = 0  // Nie znamy rozmiaru znacznika ID
                    };

                    sc = rfidReader.BeginTransaction();
                    if (sc != SCardError.Success)
                        continue;

                    SCardPCI receivePci = new(); // Informacje o kontroli protokołu IO zwrócone.
                    var sendPci = SCardPCI.GetPci(rfidReader.ActiveProtocol);

                    byte[] receiveBuffer = new byte[256];
                    byte[] command = apdu.ToArray();
                    sc = rfidReader.Transmit(
                        sendPci,            // Informacje kontrolne protokołu (T0, T1 lub Raw)
                        command,            // komenda APDU
                        receivePci,         // zwracanie informacji kontrolnych protokołu
                        ref receiveBuffer); // bufor danych

                    if (sc != SCardError.Success)
                    {
                        continue;
                    }

                    ResponseApdu responseApdu = new(receiveBuffer, IsoCase.Case2Short, rfidReader.ActiveProtocol);
                    string uid = responseApdu.HasData ? BitConverter.ToString(responseApdu.GetData()) : "Nie otrzymano uid";
                    if (uid != null)
                    {
                        uid = uid.Replace('-', ' ');
                        //uid = MyRegex().Replace(uid, "");
                    }
                    rfidReader.EndTransaction(SCardReaderDisposition.Leave);
                    rfidReader.Disconnect(SCardReaderDisposition.Reset);

                    if (uid == null)
                    {
                        Data = "";
                    }
                    else
                    {
                        Data = uid;
                    }
                    return true;
                }
                return false;
            }
            catch (Exception ex)
            { 
                return false;
            }
        }

        public bool SetRedLedState(bool ledOn)
        {
            try
            {
                using var context = new SCardContext();

                context.Establish(SCardScope.System);

                using var rfidReader = new SCardReader(context);

                var readerName = context.GetReaders().FirstOrDefault() ?? throw new Exception("Czytnik NFC nie został wykryty.");

                rfidReader.Connect(readerName, SCardShareMode.Shared, SCardProtocol.Any);

                var command = new CommandApdu(IsoCase.Case3Short, rfidReader.ActiveProtocol)
                {
                    CLA = 0xFF,
                    INS = 0x40,
                    P1 = 0x11,
                    P2 = 0x04,
                    Data = [ledOn ? (byte)0x01 : (byte)0x00]
                };

                var sendPci = SCardPCI.GetPci(rfidReader.ActiveProtocol);
                var receiveBuffer = new byte[256];
                var receivePci = new SCardPCI();
                var sc = rfidReader.Transmit(sendPci, command.ToArray(), receivePci, ref receiveBuffer);

                if (sc != SCardError.Success)
                {
                    throw new Exception("Błąd transmisji komendy APDU.");
                }

                var responseApdu = new ResponseApdu(receiveBuffer, IsoCase.Case2Short, rfidReader.ActiveProtocol);
                return responseApdu.SW1 == 0x90 && responseApdu.SW2 == 0x00; // Słowo stanu które oznacza sukces
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Błąd ustawiania stanu LED: {ex.Message}");
                return false;
            }
        }

        public bool SetLedState(bool redLedOn, bool greenLedOn, bool redLedBlinking, bool greenLedBlinking, byte t1Duration, byte t2Duration, byte blinkingCount)
        {
            try
            {
                using var context = new SCardContext();

                context.Establish(SCardScope.System);

                using var rfidReader = new SCardReader(context);

                var readerName = context.GetReaders().FirstOrDefault() ?? throw new Exception("Czytnik NFC nie został wykryty."); // Zmodyfikuj, jeśli masz więcej niż jeden czytnik.

                rfidReader.Connect(readerName, SCardShareMode.Shared, SCardProtocol.T1);
                rfidReader.BeginTransaction();

                // Budowanie komendy APDU do ustawienia diod LED
                //var ledControlByte = (byte(
                //    (redLedOn ? 1 << 0 : 0) |
                //    (greenLedOn ? 1 << 1 : 0) |
                //    (redLedBlinking ? 1 << 4 : 0) |
                //    (greenLedBlinking ? 1 << 5 : 0));
                var ledControlByte = (byte)(
                    1 << 2 | // Maska aktualizacji stanu dla czerwonej diody LED
                    1 << 4 | // Początkowy stan migania: czerwona dioda LED jest włączona
                    1 << 6  // Maska migania: czerwona dioda LED będzie migać
                );


                var command = new CommandApdu(IsoCase.Case3Short, rfidReader.ActiveProtocol)
                {
                    CLA = 0xFF, // Klasa dla komend specyficznych dla producenta
                    INS = 0x40, // Bajt instrukcji dla komendy Control
                    P1 = 0x40,  // Parametr 1 dla kontroli LED
                    P2 = 0x40,  // Parametr 2 dla kontroli LED
                    Data = [ledControlByte, t1Duration, t2Duration, blinkingCount]
                };

                if (rfidReader.ActiveProtocol == SCardProtocol.Unset)
                {
                    throw new Exception("Protokół komunikacji nie został ustawiony.");
                }


                var sendPci = SCardPCI.GetPci(rfidReader.ActiveProtocol); // Protokół kontrolny dla komendy
                var receivePci = new SCardPCI(); // Protokół kontrolny dla odpowiedzi
                var receiveBuffer = new byte[256]; // Bufor na odpowiedź

                var sc = rfidReader.Transmit(sendPci, command.ToArray(), receivePci, ref receiveBuffer);

                //rfidReader.EndTransaction(SCardReaderDisposition.Leave);
                rfidReader.Disconnect(SCardReaderDisposition.Reset);

                if (sc == SCardError.Success)
                {
                    var responseApdu = new ResponseApdu(receiveBuffer, IsoCase.Case2Short, rfidReader.ActiveProtocol);
                    // Sprawdzanie odpowiedzi od czytnika

                    if (responseApdu.SW1 == 0x90) // SW1 == 0x90 oznacza sukces
                    {
                        // Komenda zakończona sukcesem
                        return true;
                    }
                }

                return false;
            }
            catch (Exception ex)
            {
                // Obsługa wyjątków i logowanie
                return false;
            }
        }

        public bool SetPermaLedState(bool redLedOn, bool greenLedOn)
        {
            try
            {
                using var context = new SCardContext();

                context.Establish(SCardScope.System);

                using var rfidReader = new SCardReader(context);

                var readerName = context.GetReaders().FirstOrDefault() ?? throw new Exception("Czytnik NFC nie został wykryty.");

                rfidReader.Connect(readerName, SCardShareMode.Shared, SCardProtocol.Any);

                var ledControlByte = (byte)(
                    (redLedOn ? 1 << 0 : 0) |  // Końcowy stan czerwonej diody LED
                    (greenLedOn ? 1 << 1 : 0)  // Końcowy stan zielonej diody LED
                );

                var command = new CommandApdu(IsoCase.Case3Short, rfidReader.ActiveProtocol)
                {
                    CLA = 0xFF, // Klasa dla komend specyficznych dla producenta
                    INS = 0x00, // Bajt instrukcji dla komendy Control
                    P1 = 0x40,  // Parametr 1 dla kontroli LED
                    P2 = 0x14,  // Parametr 2 dla kontroli LED
                    Data = [ledControlByte] // Dane do ustawienia stanu LED
                };

                var sendPci = SCardPCI.GetPci(rfidReader.ActiveProtocol); // Informacje kontrolne protokołu dla komendy
                var receivePci = new SCardPCI(); // Informacje kontrolne protokołu dla odpowiedzi
                var receiveBuffer = new byte[256]; // Bufor na odpowiedź

                var sc = rfidReader.Transmit(sendPci, command.ToArray(), receivePci, ref receiveBuffer);

                if (sc == SCardError.Success)
                {
                    var responseApdu = new ResponseApdu(receiveBuffer, IsoCase.Case2Short, rfidReader.ActiveProtocol);
                    if (responseApdu.SW1 == 0x90) // Sukces
                    {
                        return true;
                    }
                }

                return false;
            }
            catch (Exception ex)
            {
                return false;
            }
        }

        private void CardInserted(object sender, CardStatusEventArgs e)
        {
            if (ReadCard())
            {
                OnDataChanged(EventArgs.Empty);
            }
            else
            {
                OnAlarmsChanged(EventArgs.Empty);
            }
        }

        protected virtual void OnDataChanged(EventArgs e)
        {
            DataChanged?.Invoke(this, e);
        }

        protected virtual void OnConnectionChanged(bool isConnected)
        {
            if (IsConnected != isConnected)
            {
                IsConnected = isConnected;
                ConnectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        protected virtual void OnAlarmsChanged(EventArgs e)
        {
            AlarmsChanged?.Invoke(this, e);
        }

    }

}
