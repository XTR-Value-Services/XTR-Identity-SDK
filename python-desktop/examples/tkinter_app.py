"""Run with CUSTOMER_AUTH_CLIENT_ID and CUSTOMER_AUTH_PROVIDER=MCS|XTR."""
import os
import queue
import threading
import tkinter as tk
from tkinter import messagebox, ttk

from customer_authentication import AuthenticationError, CustomerClient, Options, Provider


def main() -> None:
    window = tk.Tk()
    window.title("Customer connection")
    window.geometry("680x280")
    client_id = os.environ.get("CUSTOMER_AUTH_CLIENT_ID", "")
    if not client_id:
        messagebox.showerror("Startup configuration", "Set CUSTOMER_AUTH_CLIENT_ID to your approved public client ID.")
        window.destroy()
        return
    try:
        provider = Provider(os.environ.get("CUSTOMER_AUTH_PROVIDER", ""))
    except ValueError:
        messagebox.showerror("Startup configuration", "Set CUSTOMER_AUTH_PROVIDER to MCS or XTR.")
        window.destroy()
        return
    window.title(f"{provider.value} customer connection")
    client = CustomerClient(Options(provider, client_id))
    status = tk.StringVar(value="Sign in using your system browser.")
    events: queue.Queue[str] = queue.Queue()
    cancellation = threading.Event()
    busy = False
    closing = False
    controls: list[ttk.Button] = []
    actions = ttk.Frame(window, padding=12)
    actions.pack(fill="x")

    def run(action) -> None:
        nonlocal busy
        if busy:
            return
        busy = True
        cancellation.clear()
        status.set("Working…")
        for button in controls:
            button.state(["disabled"])

        def worker() -> None:
            try:
                events.put(action())
            except AuthenticationError as error:
                events.put(f"{error.code}: {error}")
            except Exception:
                events.put("The service is unavailable or rejected the request.")

        threading.Thread(target=worker, daemon=True).start()

    def login() -> str:
        session = client.login(cancel=cancellation)
        return "Connected as " + str(session.claims.get("name", "customer"))

    def logout() -> str:
        client.sign_out()
        return "Local session cleared. The provider connection was not revoked."

    def disconnect() -> str:
        client.disconnect()
        return "Remote connection revoked."

    for title, action in (
        ("Sign in", login),
        ("Read profile", lambda: str(client.me().get("displayName", "Customer"))),
        ("Organizations", lambda: "\n".join(item["organizationName"] for item in client.organizations()["items"])),
        ("Sign out locally", logout),
        ("Revoke connection", disconnect),
    ):
        button = ttk.Button(actions, text=title, command=lambda action=action: run(action))
        button.pack(side="left", padx=3)
        controls.append(button)
    ttk.Label(window, textvariable=status, padding=16, wraplength=630).pack(fill="both", expand=True)
    ttk.Button(window, text="Cancel sign-in", command=cancellation.set).pack(pady=8)

    def close() -> None:
        nonlocal closing
        closing = True
        cancellation.set()
        if not busy:
            client.close()
            window.destroy()

    def poll() -> None:
        nonlocal busy
        try:
            message = events.get_nowait()
        except queue.Empty:
            pass
        else:
            busy = False
            status.set(message)
            for button in controls:
                button.state(["!disabled"])
            if closing:
                close()
                return
        window.after(100, poll)

    window.protocol("WM_DELETE_WINDOW", close)
    window.after(100, poll)
    window.mainloop()


if __name__ == "__main__":
    main()
