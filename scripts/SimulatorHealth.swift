// A short-lived Simulator process, separate from the app and its request policy.
// Only the in-memory Testing host's loopback health endpoint is addressable.
import Foundation

guard CommandLine.arguments.count == 2,
      let port = UInt16(CommandLine.arguments[1]), port > 0,
      let url = URL(string: "http://127.0.0.1:\(port)/health") else { exit(2) }

let request = URLRequest(url: url, cachePolicy: .reloadIgnoringLocalCacheData, timeoutInterval: 5)
let session = URLSession(configuration: .ephemeral)
session.dataTask(with: request) { _, response, error in
    guard error == nil, let http = response as? HTTPURLResponse,
          http.url == url, http.statusCode == 200 else { exit(1) }
    exit(0)
}.resume()
dispatchMain()
