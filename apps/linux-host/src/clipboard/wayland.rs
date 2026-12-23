//! Read MIME types and payload from the same ext-data-control selection offer.
use super::{png_pixel_count, Item, MAX_BYTES, MAX_PIXELS, MIME_PNG, MIME_TEXT};
use std::{
    io::{self, Read},
    os::fd::{AsFd, AsRawFd, BorrowedFd},
    os::unix::net::UnixStream,
    path::Path,
    sync::Mutex,
    time::{Duration, Instant},
};
use wayland_client::{
    delegate_noop, event_created_child,
    protocol::{wl_callback, wl_registry, wl_seat},
    Connection, Dispatch, EventQueue, Proxy, QueueHandle,
};
use wayland_protocols::ext::data_control::v1::client::{
    ext_data_control_device_v1 as device, ext_data_control_manager_v1 as manager,
    ext_data_control_offer_v1 as offer,
};

const CAPTURE_TIMEOUT: Duration = Duration::from_secs(3);

type Offer = offer::ExtDataControlOfferV1;

#[derive(Default)]
struct State {
    seat: Option<wl_seat::WlSeat>,
    manager: Option<manager::ExtDataControlManagerV1>,
    selection: Option<Offer>,
    primary: Option<Offer>,
    selection_seen: bool,
    finished: bool,
    synced: bool,
}

impl Dispatch<wl_registry::WlRegistry, ()> for State {
    fn event(
        state: &mut Self,
        registry: &wl_registry::WlRegistry,
        event: wl_registry::Event,
        _: &(),
        _: &Connection,
        qh: &QueueHandle<Self>,
    ) {
        if let wl_registry::Event::Global {
            name, interface, ..
        } = event
        {
            match interface.as_str() {
                "wl_seat" if state.seat.is_none() => {
                    state.seat = Some(registry.bind(name, 1, qh, ()));
                }
                "ext_data_control_manager_v1" if state.manager.is_none() => {
                    state.manager = Some(registry.bind(name, 1, qh, ()));
                }
                _ => {}
            }
        }
    }
}

delegate_noop!(State: ignore wl_seat::WlSeat);
delegate_noop!(State: ignore manager::ExtDataControlManagerV1);

impl Dispatch<wl_callback::WlCallback, ()> for State {
    fn event(
        state: &mut Self,
        _: &wl_callback::WlCallback,
        _: wl_callback::Event,
        _: &(),
        _: &Connection,
        _: &QueueHandle<Self>,
    ) {
        state.synced = true;
    }
}

#[derive(Default)]
struct MimeTypes(Mutex<Vec<String>>);

impl Dispatch<Offer, MimeTypes> for State {
    fn event(
        _: &mut Self,
        _: &Offer,
        event: offer::Event,
        types: &MimeTypes,
        _: &Connection,
        _: &QueueHandle<Self>,
    ) {
        if let offer::Event::Offer { mime_type } = event {
            types.0.lock().unwrap().push(mime_type);
        }
    }
}

impl Dispatch<device::ExtDataControlDeviceV1, ()> for State {
    event_created_child!(State, device::ExtDataControlDeviceV1, [
        device::EVT_DATA_OFFER_OPCODE => (Offer, MimeTypes::default())
    ]);

    fn event(
        state: &mut Self,
        _: &device::ExtDataControlDeviceV1,
        event: device::Event,
        _: &(),
        _: &Connection,
        _: &QueueHandle<Self>,
    ) {
        let (current, replacement) = match event {
            device::Event::Selection { id } => {
                state.selection_seen = true;
                (&mut state.selection, id)
            }
            device::Event::PrimarySelection { id } => (&mut state.primary, id),
            device::Event::Finished => {
                state.finished = true;
                return;
            }
            _ => return,
        };
        if *current != replacement {
            if let Some(previous) = std::mem::replace(current, replacement) {
                previous.destroy();
            }
        }
    }
}

fn unavailable() -> io::Error {
    io::Error::other("Wayland clipboard unavailable")
}

fn timeout() -> io::Error {
    io::Error::new(io::ErrorKind::TimedOut, "Wayland clipboard deadline")
}

fn wait_readable(fd: BorrowedFd<'_>, deadline: Instant) -> io::Result<()> {
    loop {
        let remaining = deadline
            .checked_duration_since(Instant::now())
            .ok_or_else(timeout)?;
        let mut descriptor = libc::pollfd {
            fd: fd.as_raw_fd(),
            events: libc::POLLIN,
            revents: 0,
        };
        // All deadlines are at most CAPTURE_TIMEOUT; round up to a millisecond.
        let millis = remaining.as_millis().max(1) as libc::c_int;
        let result = unsafe { libc::poll(&mut descriptor, 1, millis) };
        if result > 0 {
            return Ok(());
        }
        if result == 0 {
            return Err(timeout());
        }
        let error = io::Error::last_os_error();
        if error.kind() != io::ErrorKind::Interrupted {
            return Err(error);
        }
    }
}

/// A Wayland sync barrier with the same deadline as the payload read. The
/// normal blocking roundtrip API could otherwise stall on a compositor error.
fn barrier(
    connection: &Connection,
    queue: &mut EventQueue<State>,
    state: &mut State,
    deadline: Instant,
) -> io::Result<()> {
    state.synced = false;
    connection.display().sync(&queue.handle(), ());
    queue.flush().map_err(|_| unavailable())?;
    loop {
        queue.dispatch_pending(state).map_err(|_| unavailable())?;
        if state.finished {
            return Err(unavailable());
        }
        if state.synced {
            return Ok(());
        }
        if let Some(guard) = queue.prepare_read() {
            wait_readable(guard.connection_fd(), deadline)?;
            guard.read().map_err(|_| unavailable())?;
        }
    }
}

fn offered_format(types: &[String]) -> Option<(u8, &'static str)> {
    if types.iter().any(|mime| {
        mime.to_ascii_lowercase().contains("passwordmanagerhint")
            || matches!(
                mime.as_str(),
                "text/uri-list" | "x-special/gnome-copied-files"
            )
    }) {
        return None;
    }
    [
        (2, MIME_PNG),
        (1, MIME_TEXT),
        (1, "text/plain"),
        (1, "UTF8_STRING"),
    ]
    .into_iter()
    .find(|(_, mime)| types.iter().any(|offered| offered == mime))
}

pub(super) fn read_selection_at(socket: Option<&Path>) -> io::Result<Option<Item>> {
    let deadline = Instant::now() + CAPTURE_TIMEOUT;
    let connection = match socket {
        Some(path) => Connection::from_socket(UnixStream::connect(path)?),
        None => Connection::connect_to_env(),
    }
    .map_err(|_| unavailable())?;
    let mut queue = connection.new_event_queue();
    let mut state = State::default();
    let qh = queue.handle();
    connection.display().get_registry(&qh, ());
    barrier(&connection, &mut queue, &mut state, deadline)?;
    let manager = state.manager.as_ref().ok_or_else(unavailable)?;
    let seat = state.seat.as_ref().ok_or_else(unavailable)?;
    let _device = manager.get_data_device(seat, &qh, ());
    barrier(&connection, &mut queue, &mut state, deadline)?;
    if !state.selection_seen {
        return Err(unavailable());
    }
    let Some(offer) = state.selection.clone() else {
        return Ok(None); // Explicit nil selection event, not a failed read.
    };
    let types = offer.data::<MimeTypes>().ok_or_else(unavailable)?;
    let Some((kind, mime)) = offered_format(&types.0.lock().unwrap()) else {
        return Ok(None); // Explicitly sensitive or unsupported offer.
    };
    let (mut reader, writer) = io::pipe()?;
    // The compositor transfers this particular offer, never the current
    // selection from a second connection. No sensitive offer is requested.
    offer.receive(mime.into(), writer.as_fd());
    drop(writer);
    queue.flush().map_err(|_| unavailable())?;

    let mut bytes = Vec::new();
    let mut buffer = [0; 64 * 1024];
    while bytes.len() <= MAX_BYTES {
        wait_readable(reader.as_fd(), deadline)?;
        let limit = buffer.len().min(MAX_BYTES + 1 - bytes.len());
        match reader.read(&mut buffer[..limit]) {
            Ok(0) => break,
            Ok(count) => bytes.extend_from_slice(&buffer[..count]),
            Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
            Err(error) => return Err(error),
        }
    }
    drop(reader);
    // Dispatch replacement and finished events queued during the transfer.
    // Even successfully received bytes are discarded if the offer expired.
    barrier(&connection, &mut queue, &mut state, deadline)?;
    if state.selection.as_ref() != Some(&offer) || !offer.is_alive() {
        return Err(io::Error::new(
            io::ErrorKind::Interrupted,
            "Wayland clipboard selection changed during capture",
        ));
    }
    // A reliably captured local selection may exceed the transfer budget.
    // Skip it without treating a valid oversized image as a read failure.
    if bytes.len() > MAX_BYTES || (kind == 2 && png_pixel_count(&bytes)? > MAX_PIXELS) {
        return Ok(None);
    }
    Item::new(kind, bytes).map(Some)
}
