//! Read MIME types and payload from the same ext-data-control selection offer.
use super::{png_pixel_count, Item, MAX_BYTES, MAX_PIXELS, MIME_PNG, MIME_TEXT};
use std::{
    io::{self, Read, Write},
    os::fd::{AsFd, AsRawFd, BorrowedFd, OwnedFd},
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
    ext_data_control_offer_v1 as offer, ext_data_control_source_v1 as source,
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
    generation: u64,
    finished: bool,
    synced: bool,
    owned_source: Option<source::ExtDataControlSourceV1>,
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
                state.generation = state.generation.wrapping_add(1);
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

// The marker identifies a locally published file selection without relying on
// content equality (a user can explicitly copy the same files again).
pub(crate) const FILE_MARKER_PREFIX: &str = "application/x-po-link-file-copy-";

struct PublishedFiles {
    marker: String,
    gnome: Vec<u8>,
    uris: Vec<u8>,
}

impl PublishedFiles {
    fn bytes(&self, mime: &str) -> Option<&[u8]> {
        match mime {
            "x-special/gnome-copied-files" => Some(&self.gnome),
            "text/uri-list" => Some(&self.uris),
            marker if marker == self.marker => Some(b"1"),
            _ => None,
        }
    }
}

fn send_selection(fd: OwnedFd, bytes: &[u8]) -> io::Result<()> {
    let flags = unsafe { libc::fcntl(fd.as_raw_fd(), libc::F_GETFL) };
    if flags < 0
        || unsafe { libc::fcntl(fd.as_raw_fd(), libc::F_SETFL, flags | libc::O_NONBLOCK) } < 0
    {
        return Err(io::Error::last_os_error());
    }
    let mut output = std::fs::File::from(fd);
    let mut remaining = bytes;
    let deadline = Instant::now() + CAPTURE_TIMEOUT;
    while !remaining.is_empty() {
        wait_event(output.as_fd(), libc::POLLOUT, deadline)?;
        match output.write(remaining) {
            Ok(0) => {
                return Err(io::Error::new(
                    io::ErrorKind::WriteZero,
                    "clipboard source closed",
                ))
            }
            Ok(count) => remaining = &remaining[count..],
            Err(error)
                if matches!(
                    error.kind(),
                    io::ErrorKind::WouldBlock | io::ErrorKind::Interrupted
                ) => {}
            Err(error) => return Err(error),
        }
    }
    Ok(())
}

impl Dispatch<source::ExtDataControlSourceV1, PublishedFiles> for State {
    fn event(
        state: &mut Self,
        source: &source::ExtDataControlSourceV1,
        event: source::Event,
        data: &PublishedFiles,
        _: &Connection,
        _: &QueueHandle<Self>,
    ) {
        match event {
            source::Event::Send { mime_type, fd } => {
                if let Some(bytes) = data.bytes(&mime_type) {
                    let _ = send_selection(fd, bytes);
                }
            }
            source::Event::Cancelled => {
                if state.owned_source.as_ref() == Some(source) {
                    state.owned_source = None;
                }
                source.destroy();
            }
            _ => {}
        }
    }
}

fn unavailable() -> io::Error {
    io::Error::other("Wayland clipboard unavailable")
}

fn timeout() -> io::Error {
    io::Error::new(io::ErrorKind::TimedOut, "Wayland clipboard deadline")
}

fn wait_event(fd: BorrowedFd<'_>, events: i16, deadline: Instant) -> io::Result<()> {
    loop {
        let remaining = deadline
            .checked_duration_since(Instant::now())
            .ok_or_else(timeout)?;
        let mut descriptor = libc::pollfd {
            fd: fd.as_raw_fd(),
            events,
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
            wait_event(guard.connection_fd(), libc::POLLIN, deadline)?;
            guard.read().map_err(|_| unavailable())?;
        }
    }
}

fn offered_format(types: &[String]) -> Option<(u8, &'static str)> {
    if types.iter().any(|mime| {
        mime.to_ascii_lowercase().contains("passwordmanagerhint")
            || matches!(
                mime.as_str(),
                "text/uri-list"
                    | "x-special/gnome-copied-files"
                    | "application/x-kde-cutselection"
                    | "application/vnd.portal.filetransfer"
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

/// Persistent selection identity for file transfers, also used by the H6 reader.
pub(crate) struct Selection {
    connection: Connection,
    queue: EventQueue<State>,
    state: State,
    device: device::ExtDataControlDeviceV1,
}

impl Selection {
    pub(crate) fn open(socket: Option<&Path>) -> io::Result<Self> {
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
        let device = manager.get_data_device(seat, &qh, ());
        barrier(&connection, &mut queue, &mut state, deadline)?;
        if !state.selection_seen {
            return Err(unavailable());
        }
        Ok(Self {
            connection,
            queue,
            state,
            device,
        })
    }

    pub(crate) fn refresh(&mut self) -> io::Result<u64> {
        self.sync(Instant::now() + CAPTURE_TIMEOUT)?;
        Ok(self.state.generation)
    }

    /// Dispatch ready source requests while a file channel waits for network
    /// input, so a native paste does not have to wait for the next peer poll.
    pub(crate) fn service_pending(&mut self) -> io::Result<()> {
        self.queue
            .dispatch_pending(&mut self.state)
            .map_err(|_| unavailable())?;
        if self.state.finished {
            return Err(unavailable());
        }
        if let Some(guard) = self.queue.prepare_read() {
            let mut descriptor = libc::pollfd {
                fd: guard.connection_fd().as_raw_fd(),
                events: libc::POLLIN,
                revents: 0,
            };
            let result = unsafe { libc::poll(&mut descriptor, 1, 0) };
            if result > 0 {
                guard.read().map_err(|_| unavailable())?;
            } else if result < 0 && io::Error::last_os_error().kind() != io::ErrorKind::Interrupted
            {
                return Err(io::Error::last_os_error());
            }
        }
        self.queue
            .dispatch_pending(&mut self.state)
            .map_err(|_| unavailable())?;
        self.queue.flush().map_err(|_| unavailable())?;
        if self.state.finished {
            return Err(unavailable());
        }
        Ok(())
    }

    fn sync(&mut self, deadline: Instant) -> io::Result<()> {
        barrier(&self.connection, &mut self.queue, &mut self.state, deadline)
    }

    pub(crate) fn types(&self) -> io::Result<Vec<String>> {
        match self.state.selection.as_ref() {
            Some(offer) => Ok(offer
                .data::<MimeTypes>()
                .ok_or_else(unavailable)?
                .0
                .lock()
                .unwrap()
                .clone()),
            None => Ok(Vec::new()),
        }
    }

    pub(crate) fn read(&mut self, mime: &str, maximum: usize) -> io::Result<Vec<u8>> {
        self.read_until(mime, maximum, Instant::now() + CAPTURE_TIMEOUT)
    }

    fn read_until(&mut self, mime: &str, maximum: usize, deadline: Instant) -> io::Result<Vec<u8>> {
        if let Some(data) = self
            .state
            .owned_source
            .as_ref()
            .and_then(|source| source.data::<PublishedFiles>())
        {
            if self.types()?.contains(&data.marker) {
                let bytes = data.bytes(mime).ok_or_else(unavailable)?;
                return Ok(bytes[..bytes.len().min(maximum + 1)].to_vec());
            }
        }
        let offer = self.state.selection.clone().ok_or_else(unavailable)?;
        let generation = self.state.generation;
        let (mut reader, writer) = io::pipe()?;
        // Request bytes from the exact inspected offer, never a later selection.
        offer.receive(mime.into(), writer.as_fd());
        drop(writer);
        self.queue.flush().map_err(|_| unavailable())?;
        let mut bytes = Vec::new();
        let mut buffer = [0; 64 * 1024];
        while bytes.len() <= maximum {
            wait_event(reader.as_fd(), libc::POLLIN, deadline)?;
            let limit = buffer.len().min(maximum + 1 - bytes.len());
            match reader.read(&mut buffer[..limit]) {
                Ok(0) => break,
                Ok(count) => bytes.extend_from_slice(&buffer[..count]),
                Err(error) if error.kind() == io::ErrorKind::Interrupted => continue,
                Err(error) => return Err(error),
            }
        }
        drop(reader);
        self.sync(deadline)?;
        if self.state.generation != generation
            || self.state.selection.as_ref() != Some(&offer)
            || !offer.is_alive()
        {
            return Err(io::Error::new(
                io::ErrorKind::Interrupted,
                "Wayland clipboard selection changed during capture",
            ));
        }
        Ok(bytes)
    }
    /// Use the same observed Wayland connection for the final selection check
    /// and publication. No subprocess or remote path is involved in the commit.
    pub(crate) fn publish_files(
        &mut self,
        expected: u64,
        marker: String,
        gnome: Vec<u8>,
        uris: Vec<u8>,
        authorization: (impl FnOnce() -> bool, impl FnOnce() -> bool),
        committed: impl FnOnce(),
    ) -> io::Result<()> {
        let manager = self.state.manager.as_ref().ok_or_else(unavailable)?;
        let qh = self.queue.handle();
        let source = manager.create_data_source(
            &qh,
            PublishedFiles {
                marker: marker.clone(),
                gnome,
                uris,
            },
        );
        for mime in [
            "x-special/gnome-copied-files",
            "text/uri-list",
            marker.as_str(),
        ] {
            source.offer(mime.into());
        }
        if self.refresh()? != expected
            || !(authorization.0)()
            || self.refresh()? != expected
            || !(authorization.1)()
        {
            source.destroy();
            self.queue.flush().map_err(|_| unavailable())?;
            return Err(io::Error::new(
                io::ErrorKind::Interrupted,
                "clipboard selection changed before publication",
            ));
        }
        self.device.set_selection(Some(&source));
        self.state.owned_source = Some(source);
        committed();
        self.queue.flush().map_err(|_| unavailable())?;
        self.refresh()?;
        Ok(())
    }

    /// A completed copy remains usable when the file network channel ends.
    /// Keep serving its MIME data only while the compositor owns this source.
    pub(crate) fn retain_source(mut self, mut touch: impl FnMut() + Send + 'static) {
        if self.state.owned_source.is_none() {
            return;
        }
        let _ = std::thread::Builder::new()
            .name("clipboard-file-source".into())
            .spawn(move || {
                touch();
                let mut last = Instant::now();
                while !crate::STOP.load(std::sync::atomic::Ordering::Relaxed)
                    && self.state.owned_source.is_some()
                {
                    if self.service_pending().is_err() {
                        break;
                    }
                    if last.elapsed() >= Duration::from_secs(60) {
                        touch();
                        last = Instant::now();
                    }
                    std::thread::sleep(Duration::from_millis(50));
                }
                touch();
            });
    }
}

pub(super) fn read_selection_at(socket: Option<&Path>) -> io::Result<Option<Item>> {
    let deadline = Instant::now() + CAPTURE_TIMEOUT;
    let mut selection = Selection::open(socket)?;
    let Some((kind, mime)) = offered_format(&selection.types()?) else {
        return Ok(None);
    };
    let bytes = selection.read_until(mime, MAX_BYTES, deadline)?;
    // A reliably captured oversized selection is skipped without disconnecting.
    if bytes.len() > MAX_BYTES || (kind == 2 && png_pixel_count(&bytes)? > MAX_PIXELS) {
        return Ok(None);
    }
    Item::new(kind, bytes).map(Some)
}
