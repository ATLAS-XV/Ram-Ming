// New versions. A copy from GitHub never goes online by itself: it only opens the GitHub page, when you press the button.
// A copy installed as a Windows package asks the Microsoft Store.
using System;
using System.Text.RegularExpressions;
using System.Threading;

namespace RamMing
{
    public enum UpdateState { Folder, Unknown, Checking, Latest, Ready, Installing, Failed }

    /// <summary>Looks for a new version and installs it when you say so. Where it looks comes from outside.</summary>
    public sealed class Updater
    {
        public Func<bool> Look;                       // true when there is a new version; throws when it cannot tell. Runs in the background
        public Action<IntPtr, Action<bool>> Install;  // starts on the window's thread, answers false when it was cancelled or failed
        public Action<Action> Ui = a => a();          // back to the window's thread
        public Action Changed = delegate { }, Found = delegate { };
        public UpdateState State { get; private set; }

        public Updater(bool store) { State = store ? UpdateState.Unknown : UpdateState.Folder; }

        /// <summary>Where new versions appear. Only an address of a project on GitHub is accepted, otherwise null.</summary>
        public string Page { get; private set; }
        public string Home { set { Page = Regex.IsMatch(value ?? "", @"\Ahttps://github\.com/[A-Za-z0-9-]+/[A-Za-z0-9._-]+\z") ? value + "/releases" : null; } }

        void Go(UpdateState s) { State = s; Changed(); }

        /// <summary>byItself: tell the user only when there is something to tell.</summary>
        public void Check(bool byItself)
        {
            if (State == UpdateState.Folder || State == UpdateState.Checking || State == UpdateState.Installing || State == UpdateState.Ready) return;
            UpdateState before = State;
            Go(UpdateState.Checking);
            ThreadPool.QueueUserWorkItem(delegate
            {
                bool? found = null;
                try { found = Look(); } catch (Exception) { } // no internet, or the Store is not answering
                Ui(delegate
                {
                    Go(found == true ? UpdateState.Ready : found == false ? UpdateState.Latest : byItself ? before : UpdateState.Failed);
                    if (found == true && byItself) Found();
                });
            });
        }

        public void Start(IntPtr window)
        {
            if (State != UpdateState.Ready) return;
            Go(UpdateState.Installing);
            try { Install(window, ok => Ui(delegate { Go(ok ? UpdateState.Latest : UpdateState.Ready); })); }
            catch (Exception) { Go(UpdateState.Failed); }
        }

        public string Text
        {
            get
            {
                switch (State)
                {
                    case UpdateState.Folder: return L.T(Page == null ? "This copy does not know where new versions are|Αυτό το αντίγραφο δεν ξέρει πού βγαίνουν οι νέες εκδόσεις" : "New versions appear on GitHub|Οι νέες εκδόσεις βγαίνουν στο GitHub");
                    case UpdateState.Checking: return L.T("Looking for a new version…|Ψάχνω για νέα έκδοση…");
                    case UpdateState.Latest: return L.T("You have the latest version|Έχεις την τελευταία έκδοση");
                    case UpdateState.Ready: return L.T("A new version is ready. Ram-Ming restarts by itself.|Υπάρχει νέα έκδοση. Το Ram-Ming ξανανοίγει μόνο του.");
                    case UpdateState.Installing: return L.T("Installing. Ram-Ming restarts by itself.|Γίνεται εγκατάσταση. Το Ram-Ming ξανανοίγει μόνο του.");
                    case UpdateState.Failed: return L.T("Could not reach the Microsoft Store. Try again later.|Το Microsoft Store δεν απαντά. Δοκίμασε αργότερα.");
                    default: return L.T("Checked once a day|Ελέγχεται μία φορά τη μέρα");
                }
            }
        }

        public string Button { get { return L.T(State == UpdateState.Folder ? (Page == null ? null : "Open page|Άνοιγμα") : State == UpdateState.Ready ? "Install|Εγκατάσταση" : "Check now|Έλεγχος τώρα"); } }
        public bool CanPress { get { return State != UpdateState.Checking && State != UpdateState.Installing; } }
    }
}
